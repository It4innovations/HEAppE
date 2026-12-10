using System;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.DataTransfer.Models;
using HEAppE.RestApi.InputValidator;
using HEAppE.RestApiModels.DataTransfer;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.DataTransfer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SshCaAPI;
using HEAppE.RestApi.Logging;
using HEAppE.RestApi.Authentication;

namespace HEAppE.RestApi.Controllers;

/// <summary>
///     Data Transfer controller
/// </summary>
[ApiController]
[Route("heappe/[controller]")]
[Produces("application/json")]
[LogBehavior(LoggingBehavior.HeadersOnly)]
public class DataTransferController : BaseController<DataTransferController>
{
    #region Instances

    /// <summary>
    ///     Service provider
    /// </summary>
    private readonly IDataTransferService _service;

    #endregion

    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="logger">Logger instance</param>
    /// <param name="userOrgService"></param>
    /// <param name="httpContextKeys"></param>
    /// <param name="sshCertificateAuthorityService"></param>
    /// <param name="memoryCache">Memory cache provider</param>
    public DataTransferController(ILogger<DataTransferController> logger, IMemoryCache memoryCache, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, 
       IHttpContextKeys httpContextKeys, IExpirioService expirioService) : base(logger,memoryCache)
    {
        _service = new DataTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
    }

    #endregion

    #region Methods

    /// <summary>
    ///     Create Data Transfer
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("RequestDataTransfer")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(170)]
    [ProducesResponseType(typeof(DataTransferMethodExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RequestDataTransfer(GetDataTransferMethodModel model)
    {
        var validationResult = new DataTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(
            await _service.RequestDataTransfer(model.IpAddress, model.Port, model.SubmittedTaskInfoId));
    }

    /// <summary>
    ///     Close Data Transfer
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("CloseDataTransfer")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(220)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CloseDataTransfer(EndDataTransferModel model)
    {
        var validationResult = new DataTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        await _service.CloseDataTransfer(model.UsedTransferMethod);
        return Ok("CloseDataTransfer");
    }

    /// <summary>
    ///     Send HTTP GET to Job node
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("HttpGetToJobNode")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(50000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> HttpGetToJobNodeAsync(HttpGetToJobNodeModel model)
    {
        var validationResult = new DataTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var nodeResponse = await _service.HttpGetToJobNodeAsync(model.HttpRequest, model.HttpHeaders, model.SubmittedTaskInfoId,
            model.NodeIPAddress, model.NodePort);

        var contentType = !string.IsNullOrWhiteSpace(nodeResponse.ContentType) ? nodeResponse.ContentType : "application/json; charset=utf-8";
        return new ContentResult
        {
            Content = nodeResponse.Content ?? string.Empty,
            ContentType = contentType,
            StatusCode = nodeResponse.StatusCode
        };
    }

    /// <summary>
    ///     Send HTTP POST to Job node
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("HttpPostToJobNode")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(5000000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> HttpPostToJobNodeAsync(HttpPostToJobNodeModel model)
    {
        var validationResult = new DataTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var nodeResponse = await _service.HttpPostToJobNodeAsync(model.HttpRequest, model.HttpHeaders, model.HttpPayload,
            model.SubmittedTaskInfoId, model.NodeIPAddress, model.NodePort);

        var contentType = !string.IsNullOrWhiteSpace(nodeResponse.ContentType) ? nodeResponse.ContentType : "application/json; charset=utf-8";
        return new ContentResult
        {
            Content = nodeResponse.Content ?? string.Empty,
            ContentType = contentType,
            StatusCode = nodeResponse.StatusCode
        };
    }
    
    /// <summary>
    /// HttpPostToJobNodeStream
    /// </summary>
    /// <param name="model"></param>
    [HttpPost("HttpPostToJobNodeStream")]
    [Authorize]
    [JwtIntrospectionAuthorize]
    [RequestSizeLimit(5000000)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task HttpPostToJobNodeStream([FromBody] HttpPostToJobNodeModel model)
    {
        _logger.LogInformation($"Endpoint: \"DataTransfer\" Method: \"HttpPostToJobNodeStream\" Parameters: \"{model}\"");
        
        var validationResult = new DataTransferValidator(model).Validate();
        if (!validationResult.IsValid)
        {
            Response.ContentType = "text/plain";
            _logger.LogInformation("Validation failed: {Message}", validationResult.Message);
            await Response.WriteAsync($"Validation failed: {validationResult.Message}\n");
            await Response.Body.FlushAsync();
            return;
        }
        
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.Append("Cache-Control", "no-cache, no-store, must-revalidate");
        Response.Headers.Append("Pragma", "no-cache");
        Response.Headers.Append("Expires", "0");
        Response.Headers.Append("Connection", "keep-alive");
        Response.Headers.Append("X-Accel-Buffering", "no"); // Nginx
        Response.Headers.Append("X-Content-Type-Options", "nosniff");
        
        try
        {
            await _service.HttpPostToJobNodeStreamAsync(
                model.HttpRequest,
                model.HttpHeaders,
                model.HttpPayload,
                model.SubmittedTaskInfoId,
                model.NodeIPAddress,
                model.NodePort,
                Response.Body,
                HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error during HttpPostToJobNodeStream: {ex.Message}");
            await Response.WriteAsync($"data: Error: {ex.Message}\n\n");
            await Response.Body.FlushAsync();
        }
    }


    #endregion
}