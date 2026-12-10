using System;
using System.Linq;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.ExtModels.ClusterInformation.Converts;
using HEAppE.RestApiModels.Management;
using HEAppE.Utils.Validation;

#pragma warning disable CS0612

namespace HEAppE.RestApi.InputValidator;

public class ManagementValidator : AbstractValidator
{
    public ManagementValidator(object validationObj) : base(validationObj)
    {
    }

    public override ValidationResult Validate()
    {
        var message = _validationObject switch
        {
            CreateCommandTemplateFromGenericModel ext => ValidateCreateCommandTemplateModel(ext),
            CreateCommandTemplateModel ext => ValidateCreateCommandTemplateModel(ext),
            ModifyCommandTemplateFromGenericModel ext => ValidateModifyCommandTemplateModel(ext),
            ModifyCommandTemplateModel ext => ValidateModifyCommandTemplateModel(ext),
            RemoveCommandTemplateModel ext => ValidateRemoveCommandTemplateModel(ext),
            CreateCommandTemplateParameterModel ext => ValidateCreateCommandTemplateParameterModel(ext),
            ModifyCommandTemplateParameterModel ext => ValidateModifyCommandTemplateParameterModel(ext),
            RemoveCommandTemplateParameterModel ext => ValidateRemoveCommandTemplateParameterModel(ext),
            CreateSecureShellKeyModelObsolete ext => ValidateCreateSecureShellKeyModelObsolete(ext),
            RegenerateSecureShellKeyModelObsolete ext => ValidateRecreateSecureShellKeyModel(ext),
            RemoveSecureShellKeyModelObsolete ext => ValidateRemoveSecureShellKeyModel(ext),
            GetSecureShellKeysModel ext => ValidateGetSecureShellKeysModel(ext),
            CreateSecureShellKeyModel ext => ValidateCreateSecureShellKeyModel(ext),
            RegenerateSecureShellKeyModel ext => ValidateRecreateSecureShellKeyModel(ext),
            RemoveSecureShellKeyModel ext => ValidateRemoveSecureShellKeyModel(ext),
            CreateProjectModel ext => ValidateCreateProjectModel(ext),
            ModifyProjectModel ext => ValidateModifyProjectModel(ext),
            RemoveProjectModel ext => ValidateRemoveProjectModel(ext),
            CreateProjectAssignmentToClusterModel ext => ValidateCreateProjectAssignmentToClusterModel(ext),
            ModifyProjectAssignmentToClusterModel ext => ValidateModifyProjectAssignmentToClusterModel(ext),
            RemoveProjectAssignmentToClusterModel ext => ValidateRemoveProjectAssignmentToClusterModel(ext),
            InitializeClusterScriptDirectoryModel ext => ValidateInitializeClusterScriptDirectoryModel(ext),
            TestClusterAccessForAccountModelObsolete ext => ValidateTestClusterAccessForAccountModel(ext),
            TestClusterAccessForAccountModel ext => ValidateTestClusterAccessForAccountModel(ext),
            ListCommandTemplatesModel ext => ValidateListCommandTemplatesModel(ext),
            ListCommandTemplateModel ext => ValidateListCommandTemplateModel(ext),
            ListSubProjectModel ext => ValidateListSubProjectModel(ext),
            ListSubProjectsModel ext => ValidateListSubProjectsModel(ext),
            CreateSubProjectModel ext => ValidateCreateSubProjectModel(ext),
            ModifySubProjectModel ext => ValidateModifySubProjectModel(ext),
            RemoveSubProjectModel ext => ValidateRemoveSubProjectModel(ext),
            ComputeAccountingModel ext => ValidateComputeAccountingModel(ext),
            CreateClusterModel ext => ValidateCreateClusterModel(ext),
            ModifyClusterModel ext => ValidateUpdateClusterModel(ext),
            RemoveClusterModel ext => ValidateRemoveClusterModel(ext),
            CreateClusterNodeTypeModel ext => ValidateCreateClusterNodeTypeModel(ext),
            ModifyClusterNodeTypeModel ext => ValidateModifyClusterNodeTypeModel(ext),
            RemoveClusterNodeTypeModel ext => ValidateRemoveClusterNodeTypeModel(ext),
            CreateClusterProxyConnectionModel ext => ValidateCreateClusterProxyConnectionModel(ext),
            ModifyClusterProxyConnectionModel ext => ValidateModifyClusterProxyConnectionModel(ext),
            RemoveClusterProxyConnectionModel ext => ValidateRemoveClusterProxyConnectionModel(ext),
            CreateFileTransferMethodModel ext => ValidateCreateFileTransferMethodModel(ext),
            ModifyFileTransferMethodModel ext => ValidateModifyFileTransferMethodModel(ext),
            RemoveFileTransferMethodModel ext => ValidateRemoveFileTransferMethodModel(ext),
            CreateClusterNodeTypeAggregationModel ext => ValidateCreateClusterNodeTypeAggregationModel(ext),
            ModifyClusterNodeTypeAggregationModel ext => ValidateModifyClusterNodeTypeAggregationModel(ext),
            RemoveClusterNodeTypeAggregationModel ext => ValidateRemoveClusterNodeTypeAggregationModel(ext),
            CreateClusterNodeTypeAggregationAccountingModel ext =>
                ValidateCreateClusterNodeTypeAggregationAccountingModel(ext),
            RemoveClusterNodeTypeAggregationAccountingModel ext =>
                ValidateRemoveClusterNodeTypeAggregationAccountingModel(ext),
            CreateAccountingModel ext => ValidateCreateAccountingModel(ext),
            ModifyAccountingModel ext => ValidateModifyAccountingModel(ext),
            RemoveAccountingModel ext => ValidateRemoveAccountingModel(ext),
            CreateProjectClusterNodeTypeAggregationModel ext =>
                ValidateCreateProjectClusterNodeTypeAggregationModel(ext),
            ModifyProjectClusterNodeTypeAggregationModel ext =>
                ValidateModifyProjectClusterNodeTypeAggregationModel(ext),
            RemoveProjectClusterNodeTypeAggregationModel ext =>
                ValidateRemoveProjectClusterNodeTypeAggregationModel(ext),
            AccountingStateModel ext => ValidateAccountingStateModel(ext),
            ListDatabaseBackupsModel ext => ValidateListDatabaseBackupsModel(ext),
            RestoreDatabaseModel ext => ValidateRestoreDatabaseModel(ext),
            ModifyClusterAuthenticationCredentialModel ext => ValidateModifyClusterAuthenticationCredentialModel(ext),
            StatusModel ext => ValidateStatusModel(ext),
            CreateAdaptorUserModel ext => ValidateCreateAdaptorUserModel(ext),
            ModifyAdaptorUserModel ext => ValidateModifyAdaptorUserModel(ext),
            SetAdaptorUserBlockStatusModel ext => ValidateSetAdaptorUserBlockStatusModel(ext),
            DeleteAdaptorUserModel ext => ValidateDeleteAdaptorUserModel(ext),
            AssignAdaptorUserToProjectModel ext => ValidateAssignAdaptorUserToProjectModel(ext),
            ListAdaptorUsersInProjectModel ext => ValidateListAdaptorUsersInProjectModel(ext),
            ListAdaptorUsersInUserGroupModel ext => ValidateListAdaptorUsersInUserGroupModel(ext),
            AssignAdaptorUserToUserGroupModel ext => ValidateAssignAdaptorUserToUserGroupModel(ext),
            ListAdaptorUsersModel ext => ValidateListAdaptorUsersModel(ext),
            GetJobsMonitoringModel ext => ValidateGetJobsMonitoringModel(ext),
            GetExternalServicesReportModel ext => ValidateGetExternalServicesReportModel(ext),
            GetJobExternalServiceLogsModel ext => ValidateGetJobExternalServiceLogsModel(ext),
            GetExternalServicesStatisticsModel ext => ValidateGetExternalServicesStatisticsModel(ext),
            AssignSystemRoleToUserModel ext => ValidateAssignSystemRoleToUserModel(ext),
            RemoveSystemRoleFromUserModel ext => ValidateRemoveSystemRoleFromUserModel(ext),
            _ => string.Empty
        };

        return new ValidationResult(string.IsNullOrEmpty(message), message);
    }

    private string ValidateListAdaptorUsersModel(ListAdaptorUsersModel ext)
    {
        return _messageBuilder.ToString();
    }

    private string ValidateAssignAdaptorUserToUserGroupModel(AssignAdaptorUserToUserGroupModel ext)
    {
        ValidateId(ext.UserGroupId, "UserGroupId");
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateListAdaptorUsersInUserGroupModel(ListAdaptorUsersInUserGroupModel ext)
    {
        ValidateId(ext.UserGroupId, "UserGroupId");

        return _messageBuilder.ToString();
    }

    private string ValidateListAdaptorUsersInProjectModel(ListAdaptorUsersInProjectModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateAssignAdaptorUserToProjectModel(AssignAdaptorUserToProjectModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateAssignSystemRoleToUserModel(AssignSystemRoleToUserModel ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveSystemRoleFromUserModel(RemoveSystemRoleFromUserModel ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateDeleteAdaptorUserModel(DeleteAdaptorUserModel ext)
    {
        return _messageBuilder.ToString();
    }

    private string ValidateModifyAdaptorUserModel(ModifyAdaptorUserModel ext)
    {
        return _messageBuilder.ToString();
    }

    private string ValidateSetAdaptorUserBlockStatusModel(SetAdaptorUserBlockStatusModel ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateAdaptorUserModel(CreateAdaptorUserModel ext)
    {
        return _messageBuilder.ToString();
    }

    private string ValidateModifyClusterAuthenticationCredentialModel(ModifyClusterAuthenticationCredentialModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");
        
        if (string.IsNullOrEmpty(ext.OldUsername)) _messageBuilder.AppendLine("OldUsername can not be null or empty.");
        
        if (string.IsNullOrEmpty(ext.NewUsername)) _messageBuilder.AppendLine("NewUsername can not be null or empty.");

        return _messageBuilder.ToString();
    }

    private string ValidateGetSecureShellKeysModel(GetSecureShellKeysModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateAccountingStateModel(AccountingStateModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateComputeAccountingModel(ComputeAccountingModel ext)
    {
        if (ext.StartTime > ext.EndTime) _messageBuilder.AppendLine("StartTime can not be after EndTime.");

        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateListSubProjectsModel(ListSubProjectsModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveSubProjectModel(RemoveSubProjectModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateModifySubProjectModel(ModifySubProjectModel ext)
    {
        ValidateId(ext.Id, "Id");

        if (string.IsNullOrEmpty(ext.Identifier)) _messageBuilder.AppendLine("Identifier can not be null or empty.");

        if (ext.StartDate > ext.EndDate) _messageBuilder.AppendLine("StartDate can not be after EndDate.");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateSubProjectModel(CreateSubProjectModel ext)
    {
        if (string.IsNullOrEmpty(ext.Identifier)) _messageBuilder.AppendLine("Identifier can not be null or empty.");

        if (ext.StartDate > ext.EndDate) _messageBuilder.AppendLine("StartDate can not be after EndDate.");

        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateListSubProjectModel(ListSubProjectModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateListCommandTemplateModel(ListCommandTemplateModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateListCommandTemplatesModel(ListCommandTemplatesModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveCommandTemplateParameterModel(RemoveCommandTemplateParameterModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyCommandTemplateParameterModel(ModifyCommandTemplateParameterModel ext)
    {
        if (string.IsNullOrEmpty(ext.Identifier)) _messageBuilder.AppendLine("Identifier can not be null or empty.");

        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateCommandTemplateParameterModel(CreateCommandTemplateParameterModel ext)
    {
        if (string.IsNullOrEmpty(ext.Identifier)) _messageBuilder.AppendLine("Identifier can not be null or empty.");

        ValidateId(ext.CommandTemplateId, "CommandTemplateId");

        return _messageBuilder.ToString();
    }

    private string ValidateTestClusterAccessForAccountModel(TestClusterAccessForAccountModelObsolete ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateTestClusterAccessForAccountModel(TestClusterAccessForAccountModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");
        
        return _messageBuilder.ToString();
    }

    private string ValidateInitializeClusterScriptDirectoryModel(InitializeClusterScriptDirectoryModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");
        
        return _messageBuilder.ToString();
    }

    private string ValidateCreateProjectAssignmentToClusterModel(CreateProjectAssignmentToClusterModel ext)
    {
        var validationResult = new PathValidator(ext.ScratchStoragePath).Validate();
        if (!validationResult.IsValid) _messageBuilder.AppendLine(validationResult.Message);

        ValidateId(ext.ProjectId, "ProjectId");

        ValidateId(ext.ClusterId, "ClusterId");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyProjectAssignmentToClusterModel(ModifyProjectAssignmentToClusterModel ext)
    {
        var validationResult1 = new PathValidator(ext.ScratchStoragePath).Validate();
        if (!validationResult1.IsValid) _messageBuilder.AppendLine(validationResult1.Message);
        
        var validationResult2 = new PathValidator(ext.ProjectStoragePath).Validate();
        if (!validationResult2.IsValid) _messageBuilder.AppendLine(validationResult2.Message);

        ValidateId(ext.ProjectId, "ProjectId");

        ValidateId(ext.ClusterId, "ClusterId");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveProjectAssignmentToClusterModel(RemoveProjectAssignmentToClusterModel ext)
    {
        ValidateId(ext.ProjectId, "ProjectId");

        ValidateId(ext.ClusterId, "ClusterId");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateProjectModel(CreateProjectModel ext)
    {
        if (string.IsNullOrEmpty(ext.AccountingString))
            _messageBuilder.AppendLine("AccountingString can not be null or empty.");

        if (ext.StartDate > ext.EndDate) _messageBuilder.AppendLine("StartDate can not be after EndDate.");

        if (!ext.UsageType.HasValue)
        {
            var validValues = Enum.GetValues(typeof(UsageType)).Cast<UsageType>();
            var validValueString = string.Join(", ", validValues.Select(e => $"{(int)e} ({e})"));
            _messageBuilder.AppendLine($"UsageType must be set, please choose between {validValueString}.");
        }

        return _messageBuilder.ToString();
    }

    private string ValidateModifyProjectModel(ModifyProjectModel ext)
    {
        if (ext.StartDate > ext.EndDate) _messageBuilder.AppendLine("StartDate can not be after EndDate.");

        if (!ext.UsageType.HasValue)
        {
            var validValues = Enum.GetValues(typeof(UsageType)).Cast<UsageType>();
            var validValueString = string.Join(", ", validValues.Select(e => $"{(int)e} ({e})"));
            _messageBuilder.AppendLine($"UsageType must be set, please choose between {validValueString}.");
        }

        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveProjectModel(RemoveProjectModel ext)
    {
        ValidateId(ext.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateSecureShellKeyModelObsolete(CreateSecureShellKeyModelObsolete ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");

        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateRecreateSecureShellKeyModel(RegenerateSecureShellKeyModelObsolete ext)
    {
        if (string.IsNullOrEmpty(ext.PublicKey)) _messageBuilder.AppendLine("PublicKey can not be null or empty.");
        
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveSecureShellKeyModel(RemoveSecureShellKeyModelObsolete ext)
    {
        if (string.IsNullOrEmpty(ext.PublicKey)) _messageBuilder.AppendLine("PublicKey can not be null or empty.");
        
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateSecureShellKeyModel(CreateSecureShellKeyModel ext)
    {
        foreach (var username in ext.Credentials.Select(x => x.Username))
            if (string.IsNullOrEmpty(username))
                _messageBuilder.AppendLine("Username can not be null or empty.");

        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateRecreateSecureShellKeyModel(RegenerateSecureShellKeyModel ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");
        
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveSecureShellKeyModel(RemoveSecureShellKeyModel ext)
    {
        if (string.IsNullOrEmpty(ext.Username)) _messageBuilder.AppendLine("Username can not be null or empty.");
        
        ValidateId(ext.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }


    private string ValidateRemoveCommandTemplateModel(RemoveCommandTemplateModel model)
    {
        ValidateId(model.CommandTemplateId, nameof(model.CommandTemplateId));
        
        return _messageBuilder.ToString();
    }

    private string ValidateModifyCommandTemplateModel(ModifyCommandTemplateFromGenericModel fromGenericModel)
    {
        ValidateId(fromGenericModel.CommandTemplateId, nameof(fromGenericModel.CommandTemplateId));

        if (ContainsIllegalCharactersForPath(fromGenericModel.ExecutableFile))
            _messageBuilder.AppendLine("ExecutableFile contains illegal characters.");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyCommandTemplateModel(ModifyCommandTemplateModel model)
    {
        ValidateId(model.Id, nameof(model.Id));

        if (ContainsIllegalCharactersForPath(model.ExecutableFile))
            _messageBuilder.AppendLine("ExecutableFile contains illegal characters.");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateCommandTemplateModel(CreateCommandTemplateFromGenericModel fromGenericModel)
    {
        ValidateId(fromGenericModel.GenericCommandTemplateId, nameof(fromGenericModel.GenericCommandTemplateId));

        if (ContainsIllegalCharactersForPath(fromGenericModel.ExecutableFile))
            _messageBuilder.AppendLine("ExecutableFile contains illegal characters.");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateCommandTemplateModel(CreateCommandTemplateModel model)
    {
        if (ContainsIllegalCharactersForPath(model.ExecutableFile))
            _messageBuilder.AppendLine("ExecutableFile contains illegal characters.");

        //validate template params
        if (model.TemplateParameters != null)
        {
            foreach (var parameter in model.TemplateParameters)
                if (string.IsNullOrEmpty(parameter.Identifier))
                    _messageBuilder.AppendLine("Identifier can not be null or empty.");
        }

        return _messageBuilder.ToString();
    }

    private string ValidateCreateClusterModel(CreateClusterModel model)
    {
        if (model.ProxyConnectionId.HasValue) ValidateId(model.ProxyConnectionId, nameof(model.ProxyConnectionId));

        ValidateFirecrestCustomConfiguration(model.SchedulerType.ConvertExtToInt(), model.CustomConfiguration);

        return _messageBuilder.ToString();
    }

    private string ValidateUpdateClusterModel(ModifyClusterModel model)
    {
        ValidateId(model.Id, nameof(model.Id));

        if (model.ProxyConnectionId.HasValue) ValidateId(model.ProxyConnectionId, nameof(model.ProxyConnectionId));

        ValidateFirecrestCustomConfiguration(model.SchedulerType.ConvertExtToInt(), model.CustomConfiguration);

        return _messageBuilder.ToString();
    }

    private void ValidateFirecrestCustomConfiguration(SchedulerType schedulerType, System.Collections.Generic.Dictionary<string, string>? customConfiguration)
    {
        if (schedulerType.HasFlag(SchedulerType.FirecRestSlurm))
        {
            if (customConfiguration == null || 
                !customConfiguration.TryGetValue("ExpirioSecretName", out var secretName) || 
                string.IsNullOrEmpty(secretName))
            {
                _messageBuilder.AppendLine("`CustomConfiguration` must contain a non-empty `ExpirioSecretName` key when `SchedulerType` is `FirecRestSlurm`.");
            }
        }
    }

    private string ValidateRemoveClusterModel(RemoveClusterModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateClusterNodeTypeModel(CreateClusterNodeTypeModel model)
    {
        if (model.NumberOfNodes.HasValue && model.NumberOfNodes <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.NumberOfNodes)));
        if (model.CoresPerNode <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.CoresPerNode)));
        if (model.MaxWalltime.HasValue && model.MaxWalltime <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.MaxWalltime)));
        if (model.ClusterId.HasValue) ValidateId(model.ClusterId, nameof(model.ClusterId));
        if (model.FileTransferMethodId.HasValue)
            ValidateId(model.FileTransferMethodId, nameof(model.FileTransferMethodId));
        if (model.ClusterNodeTypeAggregationId.HasValue)
            ValidateId(model.ClusterNodeTypeAggregationId, nameof(model.ClusterNodeTypeAggregationId));

        return _messageBuilder.ToString();
    }

    private string ValidateModifyClusterNodeTypeModel(ModifyClusterNodeTypeModel model)
    {
        ValidateId(model.Id, "Id");

        if (model.NumberOfNodes.HasValue && model.NumberOfNodes <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.NumberOfNodes)));
        if (model.CoresPerNode <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.CoresPerNode)));
        if (model.MaxWalltime.HasValue && model.MaxWalltime <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.MaxWalltime)));
        if (model.ClusterId.HasValue) ValidateId(model.ClusterId, nameof(model.ClusterId));
        if (model.FileTransferMethodId.HasValue)
            ValidateId(model.FileTransferMethodId, nameof(model.FileTransferMethodId));
        if (model.ClusterNodeTypeAggregationId.HasValue)
            ValidateId(model.ClusterNodeTypeAggregationId, nameof(model.ClusterNodeTypeAggregationId));

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveClusterNodeTypeModel(RemoveClusterNodeTypeModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateClusterProxyConnectionModel(CreateClusterProxyConnectionModel model)
    {
        if (string.IsNullOrEmpty(model.Host))
            _messageBuilder.AppendLine($"`{nameof(model.Host)}` must not be null or empty");

        if (model.Port <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.Port)));

        return _messageBuilder.ToString();
    }

    private string ValidateModifyClusterProxyConnectionModel(ModifyClusterProxyConnectionModel model)
    {
        ValidateId(model.Id, "Id");

        if (string.IsNullOrEmpty(model.Host))
            _messageBuilder.AppendLine($"`{nameof(model.Host)}` must not be null or empty");

        if (model.Port <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.Port)));

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveClusterProxyConnectionModel(RemoveClusterProxyConnectionModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateFileTransferMethodModel(CreateFileTransferMethodModel model)
    {
        ValidateId(model.ClusterId, nameof(model.ClusterId));

        if (model.Port.HasValue && model.Port <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.Port)));

        return _messageBuilder.ToString();
    }

    private string ValidateModifyFileTransferMethodModel(ModifyFileTransferMethodModel model)
    {
        ValidateId(model.Id, "Id");
        ValidateId(model.ClusterId, nameof(model.ClusterId));

        if (model.Port.HasValue && model.Port <= 0)
            _messageBuilder.AppendLine(MustBeGreaterThanZeroMessage(nameof(model.Port)));

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveFileTransferMethodModel(RemoveFileTransferMethodModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateClusterNodeTypeAggregationModel(CreateClusterNodeTypeAggregationModel model)
    {
        if (model.ValidityTo.HasValue && model.ValidityTo <= model.ValidityFrom)
            _messageBuilder.AppendLine($"{model.ValidityTo} must be greater than {model.ValidityFrom}");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyClusterNodeTypeAggregationModel(ModifyClusterNodeTypeAggregationModel model)
    {
        ValidateId(model.Id, "Id");

        if (model.ValidityTo.HasValue && model.ValidityTo <= model.ValidityFrom)
            _messageBuilder.AppendLine($"{model.ValidityTo} must be greater than {model.ValidityFrom}");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveClusterNodeTypeAggregationModel(RemoveClusterNodeTypeAggregationModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateClusterNodeTypeAggregationAccountingModel(
        CreateClusterNodeTypeAggregationAccountingModel model)
    {
        ValidateId(model.ClusterNodeTypeAggregationId, "ClusterNodeTypeAggregationId");
        ValidateId(model.AccountingId, "AccountingId");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveClusterNodeTypeAggregationAccountingModel(
        RemoveClusterNodeTypeAggregationAccountingModel model)
    {
        ValidateId(model.ClusterNodeTypeAggregationId, "ClusterNodeTypeAggregationId");
        ValidateId(model.AccountingId, "AccountingId");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateAccountingModel(CreateAccountingModel model)
    {
        if (!AccountingFormulaValidator.IsValidAccountingFormula(model.Formula))
            _messageBuilder.AppendLine($"Not valid formula '{model.Formula}'");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyAccountingModel(ModifyAccountingModel model)
    {
        ValidateId(model.Id, "Id");

        if (!AccountingFormulaValidator.IsValidAccountingFormula(model.Formula))
            _messageBuilder.AppendLine($"Not valid formula '{model.Formula}'");

        if (model.ValidityTo.HasValue && model.ValidityTo <= model.ValidityFrom)
            _messageBuilder.AppendLine($"{model.ValidityTo} must be greater than {model.ValidityFrom}");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveAccountingModel(RemoveAccountingModel model)
    {
        ValidateId(model.Id, "Id");

        return _messageBuilder.ToString();
    }

    private string ValidateCreateProjectClusterNodeTypeAggregationModel(
        CreateProjectClusterNodeTypeAggregationModel model)
    {
        ValidateId(model.ProjectId, "ProjectId");
        ValidateId(model.ClusterNodeTypeAggregationId, "ClusterNodeTypeAggregationId");

        if (model.AllocationAmount < 0) _messageBuilder.AppendLine("AllocationAmount must be greater than 0");

        return _messageBuilder.ToString();
    }

    private string ValidateModifyProjectClusterNodeTypeAggregationModel(
        ModifyProjectClusterNodeTypeAggregationModel model)
    {
        ValidateId(model.ProjectId, "ProjectId");
        ValidateId(model.ClusterNodeTypeAggregationId, "ClusterNodeTypeAggregationId");

        if (model.AllocationAmount < 0) _messageBuilder.AppendLine("AllocationAmount must be greater than 0");

        return _messageBuilder.ToString();
    }

    private string ValidateRemoveProjectClusterNodeTypeAggregationModel(
        RemoveProjectClusterNodeTypeAggregationModel model)
    {
        ValidateId(model.ProjectId, "ProjectId");
        ValidateId(model.ClusterNodeTypeAggregationId, "ClusterNodeTypeAggregationId");

        return _messageBuilder.ToString();
    }

    private string ValidateStatusModel(StatusModel model)
    {
        ValidateId(model.ProjectId, "ProjectId");

        return _messageBuilder.ToString();
    }

    private string ValidateListDatabaseBackupsModel(ListDatabaseBackupsModel model)
    {
        if (model.ToDateTime.HasValue && model.ToDateTime < model.FromDateTime)
            _messageBuilder.AppendLine($"{model.ToDateTime} must be greater than {model.FromDateTime}");

        return _messageBuilder.ToString();
    }

    private string ValidateRestoreDatabaseModel(RestoreDatabaseModel model)
    {
        if (string.IsNullOrEmpty(model.BackupFileName))
            _messageBuilder.AppendLine($"BackupFileName can not be null or empty.");

        if(ContainsIllegalCharactersForFileName(model.BackupFileName))
            _messageBuilder.AppendLine($"BackupFileName contains illegal characters. Provide only file name.");

        return _messageBuilder.ToString();
    }

    private string ValidateGetJobsMonitoringModel(GetJobsMonitoringModel model)
    {
        if (model.PageSize <= 0)
            _messageBuilder.AppendLine("PageSize must be greater than 0.");

        if (model.LastJobId.HasValue && model.LastJobId.Value <= 0)
            _messageBuilder.AppendLine("LastJobId must be greater than 0.");

        return _messageBuilder.ToString();
    }

    private string ValidateGetExternalServicesReportModel(GetExternalServicesReportModel model)
    {
        if (model.From.HasValue && model.To.HasValue && model.To.Value < model.From.Value)
            _messageBuilder.AppendLine("To date must be greater than or equal to From date.");

        return _messageBuilder.ToString();
    }

    private string ValidateGetJobExternalServiceLogsModel(GetJobExternalServiceLogsModel model)
    {
        ValidateId(model.SubmittedJobInfoId, "SubmittedJobInfoId");

        return _messageBuilder.ToString();
    }

    private string ValidateGetExternalServicesStatisticsModel(GetExternalServicesStatisticsModel model)
    {
        if (model.From.HasValue && model.To.HasValue && model.To.Value < model.From.Value)
            _messageBuilder.AppendLine("To date must be greater than or equal to From date.");

        if (model.ClusterId.HasValue && model.ClusterId.Value <= 0)
            _messageBuilder.AppendLine("ClusterId must be greater than 0.");

        return _messageBuilder.ToString();
    }
}