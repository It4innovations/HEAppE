using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data.SqlTypes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.DataAccessTier;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.ClusterInformation.Converts;
using HEAppE.ExtModels.ClusterInformation.Models;
using HEAppE.ExtModels.FileTransfer.Models;
using HEAppE.ExtModels.JobManagement.Converts;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.ExtModels.Management.Converts;
using HEAppE.ExtModels.Management.Models;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.RestApi.Configuration;
using HEAppE.RestApi.InputValidator;
using HEAppE.RestApiModels.AbstractModels;
using HEAppE.RestApiModels.Management;
using HEAppE.RestApi.Logging;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.Management;
using HEAppE.ServiceTier.UserAndLimitationManagement;
using HEAppE.Utils;
using HEAppE.HpcConnectionFramework.SchedulerAdapters;
using HEAppE.BusinessLogicTier.Logic.ClusterInformation;
using SshCaAPI;
using HEAppE.RestApi.Authentication;


namespace HEAppE.RestApi.Controllers;

[ApiController]
[Route("heappe/[controller]")]
[Produces("application/json")]
public class ManagementController : BaseController<ManagementController>
{
    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="logger">Logger instance</param>
    /// <param name="userOrgService"></param>
    /// <param name="httpContextKeys"></param>
    /// <param name="sshCertificateAuthorityService"></param>
    /// <param name="memoryCache">Memory cache provider</param>
    public ManagementController(ILogger<ManagementController> logger, IMemoryCache memoryCache, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService) : base(logger,
        memoryCache)
    {
        _managementService = new ManagementService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
        _userAndManagementService = new UserAndLimitationManagementService(memoryCache, userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
    }

    #endregion

    #region Private Methods

    private void ClearListAvailableClusterMethodCache(ILogger logger, long? projectId = null)
    {
        CacheUtils.InvalidateClusterCache(logger, _cacheProvider);
        if (projectId.HasValue)
        {
            SchedulerFactory.InvalidateForProject(projectId.Value);
            AdaptorUserProjectClusterUserCache.InvalidateForProject(projectId.Value);
        }
        else
        {
            SchedulerFactory.InvalidateAll();
            HEAppE.FileTransferFramework.FileSystemFactory.InvalidateAll();
            AdaptorUserProjectClusterUserCache.InvalidateAll();
            ClusterUserCache.InvalidateAll();
        }
    }

    #endregion

    #region Instances

    private readonly IManagementService _managementService;
    private readonly IUserAndLimitationManagementService _userAndManagementService;

    #endregion

    #region Methods

    #region InstanceInformation

    /// <summary>
    ///     Get HEAppE Information
    /// </summary>
    /// <returns></returns>
    [HttpGet("InstanceInformation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(InstanceInformationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> InstanceInformation()
    {
        return await Task.Run(() =>
        {
            _userAndManagementService.ValidateUserPermissions(AdaptorUserRoleType.Administrator);
            List<ExtendedProjectInfoExt> activeProjectsExtendedInfo = new();
            using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
            {
                activeProjectsExtendedInfo = unitOfWork.ProjectRepository.GetAllActiveProjects()
                    ?.Select(p => p.ConvertIntToExtendedInfoExt()).ToList();
            }

            return Ok(new InstanceInformationExt
            {
                Name = DeploymentInformationsConfiguration.Name,
                Description = DeploymentInformationsConfiguration.Description,
                Version = DeploymentInformationsConfiguration.Version,
                DeployedIPAddress = DeploymentInformationsConfiguration.DeployedIPAddress,
                Port = DeploymentInformationsConfiguration.Port,
                URL = DeploymentInformationsConfiguration.Host,
                URLPostfix = DeploymentInformationsConfiguration.HostPostfix,
                DeploymentType = DeploymentInformationsConfiguration.DeploymentType.ConvertIntToExt(),
                ResourceAllocationTypes = DeploymentInformationsConfiguration.ResourceAllocationTypes
                    ?.Select(s => s.ConvertIntToExt()).ToList(),
                Projects = activeProjectsExtendedInfo
            });
        });
    }

    /// <summary>
    ///     Get HEAppE Version Information
    /// </summary>
    /// <returns></returns>
    [HttpGet("VersionInformation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(VersionInformationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> VersionInformation()
    {
        return await Task.Run(() =>
        {
            _userAndManagementService.ValidateUserPermissions(AdaptorUserRoleType.Submitter);
            return Ok(new VersionInformationExt
            {
                Name = DeploymentInformationsConfiguration.Name,
                Description = DeploymentInformationsConfiguration.Description,
                Version = DeploymentInformationsConfiguration.Version
            });
        });
    }

    #endregion

    #region CommandTemplate

    /// <summary>
    ///     List Command Template
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("CommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ListCommandTemplate(long id)
    {
        var model = new ListCommandTemplateModel
        {
            Id = id
        };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await Task.Run(() => _managementService.ListCommandTemplate(id)));
    }

    /// <summary>
    ///     List Command Templates
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("CommandTemplates")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ExtendedCommandTemplateExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ListCommandTemplates(long projectId)
    {
        var listCommandTemplatesModel = new ListCommandTemplatesModel{ ProjectId = projectId };
        var validationResult = new ManagementValidator(listCommandTemplatesModel).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await Task.Run(() => _managementService.ListCommandTemplates(projectId)));
    }

    /// <summary>
    ///     Create Static Command Template
    /// </summary>
    /// <param name="model">CreateCommandTemplateModel</param>
    /// <returns></returns>
    [HttpPost("CommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateCommandTemplate(CreateCommandTemplateModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = _managementService.CreateCommandTemplateModel(model.Name, model.Description,
            model.ExtendedAllocationCommand, model.ExecutableFile, model.PreparationScript, model.ProjectId,
            model.ClusterNodeTypeId);
        List<ExtendedCommandTemplateParameterExt> templateParameters = new();
        foreach (var templateParameter in model.TemplateParameters)
        {
            var createdTemplateParameter = _managementService.CreateCommandTemplateParameter(
                templateParameter.Identifier, templateParameter.Query,
                templateParameter.Description, commandTemplate.Id.Value);
            templateParameters.Add(createdTemplateParameter);
        }

        commandTemplate.TemplateParameters = templateParameters.ToArray();
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }
    
    
    /// <summary>
    ///   Create Generic Command Template
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("GenericCommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateGenericCommandTemplate(CreateGenericCommandTemplateModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = _managementService.CreateGenericCommandTemplate(model.Name, model.Description,
            model.ExtendedAllocationCommand, model.PreparationScript, model.ProjectId,
            model.ClusterNodeTypeId);
        
        List<ExtendedCommandTemplateParameterExt> templateParameters = new();
        //userScriptPath parameter
        var createdUserScriptPathParameter = _managementService.CreateCommandTemplateParameter(
            "userScriptPath", string.Empty,
            "Path to the user script file", commandTemplate.Id.Value, true);
        templateParameters.Add(createdUserScriptPathParameter);
        
        //userScriptParametres
        var createdUserScriptParametersParameter = _managementService.CreateCommandTemplateParameter(
            "userScriptParameters", string.Empty,
            "Parameters for the user script", commandTemplate.Id.Value, false);
        templateParameters.Add(createdUserScriptParametersParameter);
        
        commandTemplate.TemplateParameters = templateParameters.ToArray();
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }

    /// <summary>
    ///     Create Command Template from Generic Command Template
    /// </summary>
    /// <param name="fromGenericModel">CreateCommandTemplateFromGenericModel</param>
    /// <returns></returns>
    [HttpPost("CommandTemplateFromGeneric")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(CommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateCommandTemplateFromGeneric(CreateCommandTemplateFromGenericModel fromGenericModel)
    {
        var validationResult = new ManagementValidator(fromGenericModel).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = await _managementService.CreateCommandTemplateFromGeneric(
            fromGenericModel.GenericCommandTemplateId, fromGenericModel.Name, fromGenericModel.ProjectId,
            fromGenericModel.Description, fromGenericModel.ExtendedAllocationCommand, fromGenericModel.ExecutableFile,
            fromGenericModel.PreparationScript);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }

    /// <summary>
    ///     Modify Static Command Template
    /// </summary>
    /// <param name="model">ModifyCommandTemplateModel</param>
    /// <returns></returns>
    [HttpPut("CommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyCommandTemplate(ModifyCommandTemplateModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = _managementService.ModifyCommandTemplateModel(model.Id, model.Name, model.Description,
            model.ExtendedAllocationCommand, model.ExecutableFile, model.PreparationScript, model.ClusterNodeTypeId,
            model.IsEnabled);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }
    
    /// <summary>
    /// Modify Generic Command Template
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPut("GenericCommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyGenericCommandTemplate(ModifyGenericCommandTemplateModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = _managementService.ModifyGenericCommandTemplate(model.Id, model.Name, model.Description,
            model.ExtendedAllocationCommand, model.PreparationScript, model.ClusterNodeTypeId,
            model.IsEnabled);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }

    /// <summary>
    ///     Modify Command Template based on Generic Command Template
    /// </summary>
    /// <param name="fromGenericModel">ModifyCommandTemplateFromGenericModel</param>
    /// <returns></returns>
    [HttpPut("CommandTemplateFromGeneric")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1520)]
    [ProducesResponseType(typeof(CommandTemplateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ModifyCommandTemplateFromGeneric(ModifyCommandTemplateFromGenericModel fromGenericModel)
    {
        var validationResult = new ManagementValidator(fromGenericModel).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplate = await _managementService.ModifyCommandTemplateFromGeneric(fromGenericModel.CommandTemplateId,
            fromGenericModel.Name, fromGenericModel.ProjectId, fromGenericModel.Description,
            fromGenericModel.ExtendedAllocationCommand,
            fromGenericModel.ExecutableFile, fromGenericModel.PreparationScript);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplate);
    }

    /// <summary>
    ///     Remove Command Template
    /// </summary>
    /// <param name="model">RemoveCommandTemplateModel</param>
    /// <returns></returns>
    [HttpDelete("RemoveCommandTemplate")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveCommandTemplate(RemoveCommandTemplateModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        
        _managementService.RemoveCommandTemplate(model.CommandTemplateId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("CommandTemplate was deleted.");
    }

    #endregion

    #region CommandTemplateParameter

    /// <summary>
    ///     Get Command Template Parameter by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("CommandTemplateParameter")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateParameterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetCommandTemplateParameterById(long id)
    {
        var commandTemplateParameter = _managementService.GetCommandTemplateParameterById(id);
        return Ok(commandTemplateParameter);
    }

    /// <summary>
    ///     Create a new Command Template Parameter
    /// </summary>
    /// <param name="model">CreateCommandTemplateModel</param>
    /// <returns></returns>
    [HttpPost("CommandTemplateParameter")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(500)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateParameterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateCommandTemplateParameter(CreateCommandTemplateParameterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplateParameter = _managementService.CreateCommandTemplateParameter(model.Identifier, model.Query,
            model.Description, model.CommandTemplateId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplateParameter);
    }

    /// <summary>
    ///     Modify an existing Command Template Parameter
    /// </summary>
    /// <param name="model">ModifyCommandTemplateParameterModel</param>
    /// <returns></returns>
    [HttpPut("CommandTemplateParameter")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(500)]
    [ProducesResponseType(typeof(ExtendedCommandTemplateParameterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyCommandTemplateParameter(ModifyCommandTemplateParameterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var commandTemplateParameter = _managementService.ModifyCommandTemplateParameter(model.Id, model.Identifier,
            model.Query, model.Description);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(commandTemplateParameter);
    }


    /// <summary>
    ///     Remove an existing Command Template Parameter
    /// </summary>
    /// <param name="model">RemoveCommandTemplateParameterModel</param>
    /// <returns></returns>
    [HttpDelete("CommandTemplateParameter")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveCommandTemplateParameter(RemoveCommandTemplateParameterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var message = _managementService.RemoveCommandTemplateParameter(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(message);
    }

    #endregion


    #region  AdaptorUser
    
    /// <summary>
    /// Get Adaptor User by Username
    /// </summary>
    /// <param name="username"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("AdaptorUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetAdaptorUserByUsername(string username)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"GetAdaptorUserByUsername\"");
        var model = new CreateAdaptorUserModel{ Username = username };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUser = _managementService.GetAdaptorUserByUsername(username);
        return Ok(adaptorUser);
    }
    
    /// <summary>
    /// Create Adaptor User
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("AdaptorUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserCreatedExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateAdaptorUser(CreateAdaptorUserModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"CreateAdaptorUser\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUser = _managementService.CreateAdaptorUser(model.Username);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(adaptorUser);
    }
    
    /// <summary>
    /// Modify Adaptor User
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPut("AdaptorUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserCreatedExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    
    public IActionResult ModifyAdaptorUser(ModifyAdaptorUserModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"ModifyAdaptorUser\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUser = _managementService.ModifyAdaptorUser(model.OldUsername, model.NewUsername);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(adaptorUser);
    }

    /// <summary>
    /// Set Adaptor User Block Status
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("SetAdaptorUserBlockStatus")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserCreatedExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult SetAdaptorUserBlockStatus(SetAdaptorUserBlockStatusModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"SetAdaptorUserBlockStatus\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUser = _managementService.SetAdaptorUserBlockStatus(model.Username, model.IsBlocked);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(adaptorUser);
    }
    
    /// <summary>
    /// Delete Adaptor User
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpDelete("AdaptorUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult DeleteAdaptorUser(DeleteAdaptorUserModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"DeleteAdaptorUser\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var message = _managementService.DeleteAdaptorUser(model.Username);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(message);
    }
    
    /// <summary>
    /// List Adaptor Users
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("AdaptorUsers")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(List<AdaptorUserExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAdaptorUsers()
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"ListAdaptorUsers\"");
        var model = new ListAdaptorUsersModel();
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUsers = _managementService.ListAdaptorUsers();
        return Ok(adaptorUsers);
    }
    

    #endregion

    #region AssignAdaptorUserToProject
    /// <summary>
    /// List Adaptor Users in Project
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("AdaptorUsersInProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(List<AdaptorUserExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAdaptorUsersInProject(long projectId)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"ListAdaptorUsersInProject\"");
        var model = new ListAdaptorUsersInProjectModel{ ProjectId = projectId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUsers = _managementService.ListAdaptorUsersInProject(projectId);
        return Ok(adaptorUsers);
    }
    
    /// <summary>
    /// Assign Adaptor User to Project
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("AssignAdaptorUserToProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult AssignAdaptorUserToProject(AssignAdaptorUserToProjectModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"AssignAdaptorUserToProject\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var user = _managementService.AssignAdaptorUserToProject(model.Username, model.ProjectId, model.Role);
        ClearListAvailableClusterMethodCache(_logger, model.ProjectId);
        return Ok(user);
    }
    
    /// <summary>
    /// Remove Adaptor User from Project
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpDelete("RemoveAdaptorUserFromProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveAdaptorUserFromProject(AssignAdaptorUserToProjectModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"RemoveAdaptorUserFromProject\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var user = _managementService.RemoveAdaptorUserFromProject(model.Username, model.ProjectId, model.Role);
        ClearListAvailableClusterMethodCache(_logger, model.ProjectId);
        return Ok(user);
    }
    
    /// <summary>
    /// List Adaptor Users in User Group
    /// </summary>
    /// <param name="userGroupId"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("AdaptorUsersInUserGroup")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(List<AdaptorUserExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAdaptorUsersInUserGroup(long userGroupId)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"ListAdaptorUsersInUserGroup\"");
        var model = new ListAdaptorUsersInUserGroupModel{ UserGroupId = userGroupId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var adaptorUsers = _managementService.ListAdaptorUsersInUserGroup(userGroupId);
        return Ok(adaptorUsers);
    }
    
    /// <summary>
    /// Assign Adaptor User to User Group
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("AssignAdaptorUserToUserGroup")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult AssignAdaptorUserToUserGroup(AssignAdaptorUserToUserGroupModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"AssignAdaptorUserToUserGroup\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var user = _managementService.AssignAdaptorUserToUserGroup(model.Username, model.UserGroupId, model.Role);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(user);
    }
    
    /// <summary>
    /// Unassign Adaptor User from User Group
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("RemoveAdaptorUserFromUserGroup")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(AdaptorUserExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveAdaptorUserFromUserGroup(AssignAdaptorUserToUserGroupModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"RemoveAdaptorUserFromUserGroup\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var user = _managementService.RemoveAdaptorUserFromUserGroup(model.Username, model.UserGroupId, model.Role);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(user);
    }
    
    /// <summary>
    /// Assign System Role to User across all projects
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("AssignSystemRoleToUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(SystemRoleAssignmentExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult AssignSystemRoleToUser(AssignSystemRoleToUserModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"AssignSystemRoleToUser\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var assignment = _managementService.AssignSystemRoleToUser(model.Username, model.Role);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(assignment);
    }

    /// <summary>
    /// Remove System Role from User across all projects
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("RemoveSystemRoleFromUser")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(SystemRoleAssignmentExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveSystemRoleFromUser(RemoveSystemRoleFromUserModel model)
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"RemoveSystemRoleFromUser\"");
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        var assignment = _managementService.RemoveSystemRoleFromUser(model.Username, model.Role);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(assignment);
    }

    /// <summary>
    /// List all System Role Assignments
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("SystemRoleAssignments")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(List<SystemRoleAssignmentExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListSystemRoleAssignments()
    {
        _logger.LogInformation("Endpoint: \"Management\" Method: \"ListSystemRoleAssignments\"");
        var assignments = _managementService.ListSystemRoleAssignments();
        return Ok(assignments);
    }
    
    #endregion

    #region Project

    /// <summary>
    ///     Get project by accounting string
    /// </summary>
    /// <param name="accountingString"></param>
    /// <returns></returns>
    [HttpGet("ProjectsByAccountingStrings")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(3000)]
    [ProducesResponseType(typeof(List<ProjectExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectsByAccountingStrings([FromQuery] string[] accountingString)
    {
        if (accountingString == null || accountingString.Length == 0)
        {
            return Ok(new List<ProjectExt>());
        }

        List<ProjectExt> projects = new();
        foreach (var element in accountingString)
            try
            {
                var project = _managementService.GetProjectByAccountingString(element);
                projects.Add(project);
                _logger.LogDebug($"Project with accounting string \"{element}\" found.");
            }
            catch (RequestedObjectDoesNotExistException e)
            {
                _logger.LogWarning($"Project with accounting string \"{element}\" not found. {e.Message}");
            }

        return Ok(projects);
    }

    /// <summary>
    ///     List Projects
    /// </summary>

    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("Projects")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ProjectExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListProjects()
    {
        return Ok(_managementService.ListProjects());
    }

    /// <summary>
    ///     Get Project by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("Project")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectById(long id)
    {
        var project = _managementService.GetProjectById(id);
        return Ok(project);
    }

    /// <summary>
    ///     Create project
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("Project")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(600)]
    [ProducesResponseType(typeof(ProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateProject(CreateProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var project = _managementService.CreateProject(model.AccountingString,
            model.UsageType.HasValue ? model.UsageType.ConvertExtToInt() : UsageType.NodeHours,
            model.Name, model.Description,
            model.StartDate, model.EndDate, model.UseAccountingStringForScheduler,
            model.PIEmail, model.IsOneToOneMapping ?? false);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(project);
    }

    /// <summary>
    ///     Modify project
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("Project")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(600)]
    [ProducesResponseType(typeof(ProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyProject(ModifyProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var project = _managementService.ModifyProject(model.Id, model.UsageType.ConvertExtToInt(), model.Name,
            model.Description, model.StartDate, model.EndDate, model.UseAccountingStringForScheduler,
            model.IsOneToOneMapping ?? false);
        ClearListAvailableClusterMethodCache(_logger, model.Id);
        return Ok(project);
    }

    /// <summary>
    ///     Remove project
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("Project")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(600)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveProject(RemoveProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        ClearListAvailableClusterMethodCache(_logger, model.Id);
        _managementService.RemoveProject(model.Id);
        return Ok("Project was deleted.");
    }

    #endregion

    #region ProjectAssignmentToCluster

    /// <summary>
    ///     Get ProjectAssignmentToCluster by id
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterId"></param>
    /// <returns></returns>
    [HttpGet("ProjectAssignmentToCluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ClusterProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectAssignmentToClusterById(long projectId, long clusterId)
    {
        var clusterProject = _managementService.GetProjectAssignmentToClusterById(projectId, clusterId);
        return Ok(clusterProject);
    }

    /// <summary>
    ///     Assign project to the cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ProjectAssignmentToCluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ClusterProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateProjectAssignmentToCluster(CreateProjectAssignmentToClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterProject = _managementService.CreateProjectAssignmentToCluster(model.ProjectId, model.ClusterId,
            model.ScratchStoragePath, model.ProjectStoragePath, model.PreferredAuthType);
        ClearListAvailableClusterMethodCache(_logger, model.ProjectId);
        return Ok(clusterProject);
    }

    /// <summary>
    ///     Modify project assignment to the cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("ProjectAssignmentToCluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ClusterProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyProjectAssignmentToCluster(ModifyProjectAssignmentToClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterProject = _managementService.ModifyProjectAssignmentToCluster(model.ProjectId, model.ClusterId,
            model.ScratchStoragePath, model.ProjectStoragePath, model.PreferredAuthType);
        ClearListAvailableClusterMethodCache(_logger, model.ProjectId);
        return Ok(clusterProject);
    }

    /// <summary>
    ///     Remove project assignment to the cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ProjectAssignmentToCluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveProjectAssignmentToCluster(RemoveProjectAssignmentToClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveProjectAssignmentToCluster(model.ProjectId, model.ClusterId);
        ClearListAvailableClusterMethodCache(_logger, model.ProjectId);
        return Ok("Removed assignment of the Project to the Cluster.");
    }
    
    [HttpGet("ProjectAssignmentToClusters")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ClusterProjectExt[]), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectAssignmentToClusters(long projectId)
    {
        var clusterProject = _managementService.GetProjectAssignmentToClusters(projectId);
        return Ok(clusterProject);
    }

    #endregion

    #region Cluster

    /// <summary>
    ///     Get Cluster by id
    /// </summary>
    /// <param name="id">Cluster identifier</param>
    /// <param name="detailLevel">Level of detail/nesting returned for cluster information (Full = 0, ClustersOnly = 1, NodeTypes = 2, Projects = 3). Default is Full.</param>
    /// <returns></returns>
    [HttpGet("Cluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ExtendedClusterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterById(long id, ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full)
    {
        var cluster = _managementService.GetClusterById(id, detailLevel);
        return Ok(cluster);
    }

    /// <summary>
    ///     Create Cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("Cluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedClusterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateCluster(CreateClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var cluster = await _managementService.CreateCluster(model.Name, model.Description, model.MasterNodeName,
            model.SchedulerType.ConvertExtToInt(), model.ConnectionProtocol.ConvertExtToInt(),
            model.TimeZone, model.Port, model.UpdateJobStateByServiceAccount, model.DomainName, model.ProxyConnectionId,
            model.CustomConfiguration, model.CustomConfigurationVaultToggles);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(cluster);
    }

    /// <summary>
    ///     Update Cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("Cluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(10000)]
    [ProducesResponseType(typeof(ExtendedClusterExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ModifyCluster(ModifyClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var cluster = await _managementService.ModifyCluster(model.Id, model.Name, model.Description, model.MasterNodeName,
            model.SchedulerType.ConvertExtToInt(), model.ConnectionProtocol.ConvertExtToInt(),
            model.TimeZone, model.Port, model.UpdateJobStateByServiceAccount, model.DomainName, model.ProxyConnectionId,
            model.CustomConfiguration, model.CustomConfigurationVaultToggles);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(cluster);
    }

    /// <summary>
    ///     Remove Cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("Cluster")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveCluster(RemoveClusterModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveCluster(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("Cluster was deleted.");
    }
    
    /// <summary>
    ///     Get all clusters
    /// </summary>
    /// <param name="detailLevel">Level of detail/nesting returned for cluster information (Full = 0, ClustersOnly = 1, NodeTypes = 2, Projects = 3). Default is Full.</param>
    /// <returns></returns>
    [HttpGet("Clusters")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ExtendedClusterExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetAllClusters(ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full)
    {
        var clusters = _managementService.GetClusters(detailLevel);
        return Ok(clusters);
    }

    #endregion

    #region ClusterNodeType

    /// <summary>
    ///     List ClusterNodeTypes
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("ClusterNodeTypes")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ClusterNodeTypeExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListClusterNodeTypes()
    {
        return Ok(_managementService.ListClusterNodeTypes());
    }

    /// <summary>
    ///     Get ClusterNodeType by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("ClusterNodeType")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ClusterNodeTypeExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterNodeTypeById(long id)
    {
        var clusterNodeType = _managementService.GetClusterNodeTypeById(id);
        return Ok(clusterNodeType);
    }

    /// <summary>
    ///     Create ClusterNodeType
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ClusterNodeType")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(600)]
    [ProducesResponseType(typeof(ClusterNodeTypeExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateClusterNodeType(CreateClusterNodeTypeModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterNodeType = _managementService.CreateClusterNodeType(model.Name, model.Description,
            model.NumberOfNodes, model.CoresPerNode, model.Queue, model.QualityOfService,
            model.MaxWalltime, model.ClusterAllocationName, model.ClusterId, model.FileTransferMethodId,
            model.ClusterNodeTypeAggregationId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterNodeType);
    }

    /// <summary>
    ///     Modify ClusterNodeType
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("ClusterNodeType")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(600)]
    [ProducesResponseType(typeof(ClusterNodeTypeExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyClusterNodeType(ModifyClusterNodeTypeModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterNodeType = _managementService.ModifyClusterNodeType(model.Id, model.Name, model.Description,
            model.NumberOfNodes, model.CoresPerNode, model.Queue,
            model.QualityOfService, model.MaxWalltime, model.ClusterAllocationName, model.ClusterId,
            model.FileTransferMethodId, model.ClusterNodeTypeAggregationId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterNodeType);
    }

    /// <summary>
    ///     Remove ClusterNodeType
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ClusterNodeType")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveClusterNodeType(RemoveClusterNodeTypeModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveClusterNodeType(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("ClusterNodeType was deleted.");
    }

    #endregion

    #region ClusterProxyConnection

    /// <summary>
    ///     Get ClusterProxyConnection by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("ClusterProxyConnection")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ClusterProxyConnectionExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterProxyConnectionById(long id)
    {
        var clusterProxyConnection = _managementService.GetClusterProxyConnectionById(id);
        return Ok(clusterProxyConnection);
    }

    /// <summary>
    ///     Create ClusterProxyConnection
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ClusterProxyConnection")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(4096)]
    [ProducesResponseType(typeof(ClusterProxyConnectionExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateClusterProxyConnection(CreateClusterProxyConnectionModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterProxyConnection = _managementService.CreateClusterProxyConnection(model.Host, model.Port,
            model.Username, model.Password, model.Type);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterProxyConnection);
    }

    /// <summary>
    ///     Modify ClusterProxyConnection
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("ClusterProxyConnection")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(4096)]
    [ProducesResponseType(typeof(ClusterProxyConnectionExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyClusterProxyConnection(ModifyClusterProxyConnectionModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterProxyConnection = _managementService.ModifyClusterProxyConnection(model.Id, model.Host, model.Port,
            model.Username, model.Password, model.Type);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterProxyConnection);
    }

    /// <summary>
    ///     Remove ClusterProxyConnection
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ClusterProxyConnection")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveClusterProxyConnection(RemoveClusterProxyConnectionModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveClusterProxyConnection(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("ClusterProxyConnection was deleted.");
    }
    
    /// <summary>
    ///     Get ClusterProxyConnections 
    /// </summary>
    /// <returns></returns>
    [HttpGet("ClusterProxyConnections")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ClusterProxyConnectionExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterProxyConnections()
    {
        var clusterProxyConnection = _managementService.GetClusterProxyConnections();
        return Ok(clusterProxyConnection);
    }

    #endregion

    #region FileTransferMethod

    /// <summary>
    ///     List FileTransferMethods
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("FileTransferMethods")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<FileTransferMethodNoCredentialsExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListFileTransferMethods()
    {
        return Ok(_managementService.ListFileTransferMethods());
    }

    /// <summary>
    ///     Get FileTransferMethod by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("FileTransferMethod")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(FileTransferMethodNoCredentialsExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetFileTransferMethodById(long id)
    {
        var fileTransferMethod = _managementService.GetFileTransferMethodById(id);
        return Ok(fileTransferMethod);
    }

    /// <summary>
    ///     Create FileTransferMethod
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("FileTransferMethod")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(FileTransferMethodNoCredentialsExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateFileTransferMethod(CreateFileTransferMethodModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var fileTransferMethod = _managementService.CreateFileTransferMethod(model.ServerHostname, model.Protocol,
            model.ClusterId, model.Port);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(fileTransferMethod);
    }

    /// <summary>
    ///     Modify FileTransferMethod
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("FileTransferMethod")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(FileTransferMethodNoCredentialsExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyFileTransferMethod(ModifyFileTransferMethodModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var fileTransferMethod = _managementService.ModifyFileTransferMethod(model.Id, model.ServerHostname,
            model.Protocol, model.ClusterId, model.Port);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(fileTransferMethod);
    }

    /// <summary>
    ///     Remove FileTransferMethod
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("FileTransferMethod")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveFileTransferMethod(RemoveFileTransferMethodModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveFileTransferMethod(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("FileTransferMethod was deleted.");
    }

    #endregion

    #region ClusterNodeTypeAggregation

    /// <summary>
    ///     Get ClusterNodeTypeAggregation by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("ClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterNodeTypeAggregationById(long id)
    {
        var clusterNodeTypeAggregation = _managementService.GetClusterNodeTypeAggregationById(id);
        return Ok(clusterNodeTypeAggregation);
    }

    /// <summary>
    ///     Get all ClusterNodeTypeAggregations
    /// </summary>
    /// <returns></returns>
    [HttpGet("ClusterNodeTypeAggregations")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ClusterNodeTypeAggregationExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterNodeTypeAggregations()
    {
        var clusterNodeTypeAggregations = _managementService.GetClusterNodeTypeAggregations();
        return Ok(clusterNodeTypeAggregations);
    }

    /// <summary>
    ///     Create ClusterNodeTypeAggregations
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(ClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateClusterNodeTypeAggregation(CreateClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterNodeTypeAggregation = _managementService.CreateClusterNodeTypeAggregation(model.Name,
            model.Description, model.AllocationType, model.ValidityFrom,
            model.ValidityTo);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterNodeTypeAggregation);
    }

    /// <summary>
    ///     Modify ClusterNodeTypeAggregations
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("ClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(ClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyClusterNodeTypeAggregation(ModifyClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterNodeTypeAggregation = _managementService.ModifyClusterNodeTypeAggregation(model.Id, model.Name,
            model.Description, model.AllocationType, model.ValidityFrom,
            model.ValidityTo);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterNodeTypeAggregation);
    }

    /// <summary>
    ///     Remove ClusterNodeTypeAggregation
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveClusterNodeTypeAggregation(RemoveClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveClusterNodeTypeAggregation(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("ClusterNodeTypeAggregation was deleted.");
    }

    #endregion

    #region ClusterNodeTypeAggregationAccounting

    /// <summary>
    ///     List ClusterNodeTypeAggregationAccountings
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("ClusterNodeTypeAggregationAccountings")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ClusterNodeTypeAggregationAccountingExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListClusterNodeTypeAggregationAccountings()
    {
        return Ok(_managementService.ListClusterNodeTypeAggregationAccountings());
    }

    /// <summary>
    ///     Get ClusterNodeTypeAggregationAccounting by id
    /// </summary>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="accountingId"></param>
    /// <returns></returns>
    [HttpGet("ClusterNodeTypeAggregationAccounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(120)]
    [ProducesResponseType(typeof(ClusterNodeTypeAggregationAccountingExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetClusterNodeTypeAggregationAccountingById(long clusterNodeTypeAggregationId,
        long accountingId)
    {
        var clusterNodeTypeAggregationAccounting =
            _managementService.GetClusterNodeTypeAggregationAccountingById(clusterNodeTypeAggregationId, accountingId);
        return Ok(clusterNodeTypeAggregationAccounting);
    }

    /// <summary>
    ///     Create ClusterNodeTypeAggregationAccounting
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ClusterNodeTypeAggregationAccounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(ClusterNodeTypeAggregationAccountingExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateClusterNodeTypeAggregationAccounting(
        CreateClusterNodeTypeAggregationAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var clusterNodeTypeAggregationAccounting =
            _managementService.CreateClusterNodeTypeAggregationAccounting(model.ClusterNodeTypeAggregationId,
                model.AccountingId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(clusterNodeTypeAggregationAccounting);
    }

    /// <summary>
    ///     Remove ClusterNodeTypeAggregationAccounting
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ClusterNodeTypeAggregationAccounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(120)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveClusterNodeTypeAggregationAccounting(
        RemoveClusterNodeTypeAggregationAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveClusterNodeTypeAggregationAccounting(model.ClusterNodeTypeAggregationId,
            model.AccountingId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("ClusterNodeTypeAggregationAccounting was deleted.");
    }

    #endregion

    #region Accounting

    /// <summary>
    ///     List Accountings
    /// </summary>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("Accountings")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<AccountingExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAccountings()
    {
        return Ok(_managementService.ListAccountings());
    }

    /// <summary>
    ///     Get Accounting by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("Accounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(AccountingExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetAccountingById(long id)
    {
        var accounting = _managementService.GetAccountingById(id);
        return Ok(accounting);
    }

    /// <summary>
    ///     Create Accounting
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("Accounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(AccountingExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateAccounting(CreateAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var accounting = _managementService.CreateAccounting(model.Formula, model.ValidityFrom, model.ValidityTo);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(accounting);
    }

    /// <summary>
    ///     Modify Accounting
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("Accounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(AccountingExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyAccounting(ModifyAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var accounting = _managementService.ModifyAccounting(model.Id, model.Formula, model.ValidityFrom,
            model.ValidityTo);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(accounting);
    }

    /// <summary>
    ///     Remove Accounting
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("Accounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveAccounting(RemoveAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveAccounting(model.Id);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("Accounting was deleted.");
    }

    #endregion

    #region ProjectClusterNodeTypeAggregation

    /// <summary>
    ///     Get ProjectClusterNodeTypeAggregation by id
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <returns></returns>
    [HttpGet("ProjectClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(ProjectClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectClusterNodeTypeAggregationById(long projectId, long clusterNodeTypeAggregationId)
    {
        var projectClusterNodeTypeAggregation =
            _managementService.GetProjectClusterNodeTypeAggregationById(projectId, clusterNodeTypeAggregationId);
        return Ok(projectClusterNodeTypeAggregation);
    }

    /// <summary>
    /// Get ProjectClusterNodeTypeAggregations by ProjectId
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    [HttpGet("ProjectClusterNodeTypeAggregations")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<ProjectClusterNodeTypeAggregationExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult GetProjectClusterNodeTypeAggregations(long? projectId)
    {
        if (projectId.HasValue)
        {
            var projectClusterNodeTypeAggregations =
                _managementService.GetProjectClusterNodeTypeAggregationsByProjectId(projectId.Value);
            return Ok(projectClusterNodeTypeAggregations);
        }
        else
        {
            var projectClusterNodeTypeAggregations =
                _managementService.GetProjectClusterNodeTypeAggregations();
            return Ok(projectClusterNodeTypeAggregations);
        }
           
    }
    
    

    /// <summary>
    ///     Create ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("ProjectClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(ProjectClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateProjectClusterNodeTypeAggregation(CreateProjectClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var projectClusterNodeTypeAggregation = _managementService.CreateProjectClusterNodeTypeAggregation(
            model.ProjectId, model.ClusterNodeTypeAggregationId, model.AllocationAmount);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(projectClusterNodeTypeAggregation);
    }

    /// <summary>
    ///     Modify ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("ProjectClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(300)]
    [ProducesResponseType(typeof(ProjectClusterNodeTypeAggregationExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifyProjectClusterNodeTypeAggregation(ModifyProjectClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var projectClusterNodeTypeAggregation = _managementService.ModifyProjectClusterNodeTypeAggregation(
            model.ProjectId, model.ClusterNodeTypeAggregationId, model.AllocationAmount);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok(projectClusterNodeTypeAggregation);
    }

    /// <summary>
    ///     Remove ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("ProjectClusterNodeTypeAggregation")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(120)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveProjectClusterNodeTypeAggregation(RemoveProjectClusterNodeTypeAggregationModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveProjectClusterNodeTypeAggregation(model.ProjectId, model.ClusterNodeTypeAggregationId);
        ClearListAvailableClusterMethodCache(_logger);
        return Ok("ProjectClusterNodeTypeAggregation was deleted.");
    }

    #endregion

    #region SubProject

    /// <summary>
    ///     List SubProjects
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("SubProjects")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(List<SubProjectExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListSubProjects(long projectId)
    {
        var model = new ListSubProjectsModel
        {
            Id = projectId
        };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_managementService.ListSubProjects(projectId));
    }

    /// <summary>
    ///     List SubProject
    /// </summary>
    /// <param name="subProjectId"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("SubProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(SubProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListSubProject(long subProjectId)
    {
        var model = new ListSubProjectModel
        {
            Id = subProjectId
        };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_managementService.ListSubProject(subProjectId));
    }

    /// <summary>
    ///     Create SubProject
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("SubProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(SubProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult CreateSubProject(CreateSubProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var subProject = _managementService.CreateSubProject(model.ProjectId, model.Identifier, model.Description,
            model.StartDate, model.EndDate);
        return Ok(subProject);
    }

    /// <summary>
    ///     Modify SubProject
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPut("SubProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(SubProjectExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ModifySubProject(ModifySubProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var subProject = _managementService.ModifySubProject(model.Id, model.Identifier, model.Description,
            model.StartDate, model.EndDate);
        return Ok(subProject);
    }

    /// <summary>
    ///     Remove SubProject
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpDelete("SubProject")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(100)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult RemoveSubProject(RemoveSubProjectModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RemoveSubProject(model.Id);
        return Ok("SubProject was deleted.");
    }

    #endregion

    #region SecureShellKey

    /// <summary>
    ///     Get SSH keys for project
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    [HttpGet("SecureShellKeys")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<PublicKeyExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetSecureShellKeys(long projectId)
    {
        GetSecureShellKeysModel model = new(){ ProjectId = projectId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _managementService.GetSecureShellKeys(model.ProjectId));
    }

    /// <summary>
    ///     Generate SSH key
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("GenerateSecureShellKey")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<PublicKeyExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GenerateSecureShellKey(CreateSecureShellKeyModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        List<(string, string)> credentials =
            model.Credentials.Select(credential => (credential.Username, credential.Password)).ToList();
        return Ok(await _managementService.CreateSecureShellKey(credentials, model.ProjectId));
    }
    
    /// <summary>
    /// Modify Cluster Authentication Credential 
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPut("ModifyClusterAuthenticationCredential")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<PublicKeyExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ModifyClusterAuthenticationCredential(ModifyClusterAuthenticationCredentialModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var result = await _managementService.ModifyClusterAuthenticationCredential(model.OldUsername, model.NewUsername, model.NewPassword, model.ProjectId);
        return Ok(result);
    }

    /// <summary>
    ///     Regenerate SSH key
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("RegenerateSecureShellKey")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(PublicKeyExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RegenerateSecureShellKey(RegenerateSecureShellKeyModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _managementService.RegenerateSecureShellKey(model.Username, model.Password, string.Empty,
            model.ProjectId));
    }

    /// <summary>
    ///     Remove SSH key
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("RemoveSecureShellKey")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RemoveSecureShellKey(RemoveSecureShellKeyModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        await _managementService.RemoveSecureShellKey(model.Username, null, model.ProjectId);
        return Ok("SecureShellKey revoked");
    }

    #endregion

    /// <summary>
    ///     Initialize cluster script directory for SSH HPC Account
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("InitializeClusterScriptDirectory")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<ClusterInitReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> InitializeClusterScriptDirectory(InitializeClusterScriptDirectoryModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        List<ClusterInitReportExt> report = await _managementService.InitializeClusterScriptDirectory(model.ProjectId,
            model.OverwriteExistingProjectRootDirectory, model.Username);
        
        if(report.Any(x=> !x.IsClusterInitialized))
            return BadRequest(report);
        return Ok(report);
    }

    /// <summary>
    ///     Test cluster access for robot account
    /// </summary>
    /// <param name="username"></param>
    /// <param name="projectId"></param>
    /// <returns></returns>
    [HttpGet("TestClusterAccessForAccount")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<ClusterAccessReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> TestClusterAccessForAccount(string username, long projectId)
    {
        var validationResult = new ManagementValidator(new TestClusterAccessForAccountModel
        {
            ProjectId = projectId,
            Username = username
        }).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        List<ClusterAccessReportExt> report = await _managementService.TestClusterAccessForAccount(projectId, username);
        
        if(report.Any(x=> !x.IsClusterAccessible))
            return BadRequest(report);
        return Ok(report);
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="username"></param>
    /// <param name="projectId"></param>
    /// <returns></returns>
    [HttpGet("ClusterAccountStatus")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<ClusterAccountStatusExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ClusterAccountStatus(string username, long projectId)
    {
        var validationResult = new ManagementValidator(new TestClusterAccessForAccountModel
        {
            ProjectId = projectId,
            Username = username
        }).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        List<ClusterAccountStatusExt> report = await _managementService.ClusterAccountStatus(projectId, username);
        
        return Ok(report);
    }

    /// <summary>
    ///     Compute accounting - calculate accounting via accounting formulas
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("ComputeAccounting")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(500)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ComputeAccounting(ComputeAccountingModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.ComputeAccounting(model.StartTime, model.EndTime, model.ProjectId);
        return Ok($"Accounting triggered for project {model.ProjectId}.");
    }


    [HttpPost("AccountingState")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(200)]
    [ProducesResponseType(typeof(AccountingStateExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAccountingStates(long projectId)
    {
        var model = new AccountingStateModel{ ProjectId = projectId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        return Ok(_managementService.ListAccountingStates(projectId));
    }
    

    #region Status
    [HttpPost("Status")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(500)]
    [ProducesResponseType(typeof(StatusExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Status(long projectId, DateTime? timeFrom, DateTime? timeTo)
    {
        var model = new StatusModel{ ProjectId = projectId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        return Ok(await _managementService.Status(projectId, timeFrom, timeTo));
    }

    [HttpPost("StatusErrorLogs")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(500)]
    [ProducesResponseType(typeof(StatusCheckLogsExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult StatusErrorLogs(long projectId, DateTime? timeFrom, DateTime? timeTo)
    {
        var model = new StatusModel{ ProjectId = projectId };
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);
        return Ok(_managementService.StatusErrorLogs(projectId, timeFrom, timeTo));
    }

    /// <summary>
    ///     List database backups
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("Backups")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(List<DatabaseBackupExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListDatabaseBackups([FromQuery] ListDatabaseBackupsModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        List<DatabaseBackupExt> report = _managementService.ListDatabaseBackups(model.FromDateTime, model.ToDateTime, model.Type);

        return Ok(report);
    }

    /// <summary>
    ///     Full backup database
    /// </summary>
    /// <returns></returns>
    [HttpPost("BackupDatabase")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> BackupDatabase()
    {
        var backupFilePath = await _managementService.BackupDatabase();

        return Ok($"Full backup database was created successfully at '{backupFilePath}'.");
    }

    /// <summary>
    ///     Backup database transaction logs
    /// </summary>
    /// <returns></returns>
    [HttpPost("BackupDatabaseTransactionLogs")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult BackupDatabaseTransactionLogs()
    {
        var backupFilePath = _managementService.BackupDatabaseTransactionLogs();

        return Ok($"Database transaction logs backup was created successfully at '{backupFilePath}'.");
    }

    /// <summary>
    ///     Restore database from specified backup file
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpPost("RestoreDatabase")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult BackupDatabase(RestoreDatabaseModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        _managementService.RestoreDatabase(model.BackupFileName, model.IncludeLogs);

        return Ok($"Database was restored successfully from backup '{model.BackupFileName}'.");
    }

    /// <summary>
    ///     Export migration package containing database and vault secrets (encrypted).
    /// </summary>
    /// <param name="passphrase">Optional passphrase for encryption</param>
    /// <returns>Encrypted binary package file</returns>
    [HttpPost("ExportMigrationPackage")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [LogBehavior(LoggingBehavior.HeadersOnly)]
    [RequestSizeLimit(1000)]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ExportMigrationPackage(string? passphrase = null)
    {
        var fileBytes = await _managementService.ExportMigrationPackage(passphrase);
        var fileName = $"heappe_migration_{DateTime.Now:yyyyMMddHHmmss}.enc";

        return File(fileBytes, "application/octet-stream", fileName);
    }

    /// <summary>
    ///     Import migration package, decrypting and restoring database and vault secrets.
    /// </summary>
    /// <param name="passphrase">Optional passphrase for decryption</param>
    /// <param name="file">Encrypted migration package file (.enc)</param>
    /// <returns>Success message</returns>
    [HttpPost("ImportMigrationPackage")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [LogBehavior(LoggingBehavior.HeadersOnly)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ImportMigrationPackage(
        [FromQuery(Name = "Passphrase")] string? passphrase,
        IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            throw new InputValidationException("MigrationPackageFileMissing");
        }

        using (var stream = file.OpenReadStream())
        {
            await _managementService.ImportMigrationPackage(stream, passphrase);
        }

        return Ok("Migration package imported successfully. Database and Vault secrets restored.");
    }

    /// <summary>
    ///     Get jobs monitoring list with keyset pagination (admin only).
    /// </summary>
    /// <param name="model">Request parameters containing page size and cursor</param>
    /// <returns>Job monitoring page containing job details and next cursor ID</returns>
    [HttpPost("GetJobsMonitoring")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [ProducesResponseType(typeof(JobMonitoringPageExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetJobsMonitoring([FromBody] GetJobsMonitoringModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var result = await _managementService.GetJobsMonitoring(model.PageSize, model.LastJobId);
        return Ok(result);
    }

    /// <summary>
    ///     Get external services health report and telemetry stats (admin only).
    /// </summary>
    /// <param name="model">Request parameters containing optional time window</param>
    /// <returns>Report containing live health status and historical statistics</returns>
    [HttpPost("GetExternalServicesReport")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [ProducesResponseType(typeof(ExternalServicesReportExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetExternalServicesReport([FromBody] GetExternalServicesReportModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var result = await _managementService.GetExternalServicesReport(model.From, model.To);
        return Ok(result);
    }

    /// <summary>
    ///     Get external service and database telemetry logs for a specific job.
    /// </summary>
    /// <param name="model">Request parameters containing job ID</param>
    /// <returns>List of telemetry records for the specified job</returns>
    [HttpPost("GetJobExternalServiceLogs")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [ProducesResponseType(typeof(List<JobExternalServiceLogExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetJobExternalServiceLogs([FromBody] GetJobExternalServiceLogsModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var result = await _managementService.GetJobExternalServiceLogs(model.SubmittedJobInfoId);
        return Ok(result);
    }

    /// <summary>
    ///     Get aggregated external service and database telemetry statistics for a time window (admin only).
    /// </summary>
    /// <param name="model">Request parameters containing time window and optional filters</param>
    /// <returns>List of aggregated statistics including avg, min, max, P95, total and failed counts</returns>
    [HttpPost("GetExternalServicesStatistics")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [ProducesResponseType(typeof(List<ExternalServiceStatisticsExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetExternalServicesStatistics([FromBody] GetExternalServicesStatisticsModel model)
    {
        var validationResult = new ManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var result = await _managementService.GetExternalServicesStatistics(model.From, model.To, model.ServiceName, model.ClusterId);
        return Ok(result);
    }

    /// <summary>
    ///     Get live availability and latency status for all registered external services (admin only).
    /// </summary>
    /// <param name="model">Request parameters</param>
    /// <returns>List of live status probes for all external services</returns>
    [HttpPost("GetExternalServicesLiveStatus")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [ProducesResponseType(typeof(List<ExternalServiceLiveStatusExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetExternalServicesLiveStatus([FromBody] ExternalServicesLiveStatusModel model)
    {
        var result = await _managementService.GetExternalServicesLiveStatus();
        return Ok(result);
    }

    #endregion
    #endregion
}