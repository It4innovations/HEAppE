using FluentValidation;
using System.ComponentModel;
using HEAppE.ExternalAuthentication.Configuration;

namespace HEAppE.ExtModels.General.Models;

/// <summary>
/// Authorized submitted job id model
/// </summary>
[Description("Authorized submitted job id model")]
public class AuthorizedSubmittedJobIdModel
{
    #region Properties

    /// <summary>
    /// Submitted job info id
    /// </summary>
    [Description("Submitted job info id")] 
    public long SubmittedJobInfoId { get; set; }

    #endregion

    #region Constructors

    public AuthorizedSubmittedJobIdModel()
    {
    }

    public AuthorizedSubmittedJobIdModel(long submittedJobInfoId)
    {
        SubmittedJobInfoId = submittedJobInfoId;
    }

    #endregion
}

public class AuthorizedSubmittedJobIdModelValidator : AbstractValidator<AuthorizedSubmittedJobIdModel>
{
    public AuthorizedSubmittedJobIdModelValidator()
    {
        RuleFor(x => x.SubmittedJobInfoId).NotEmpty().GreaterThan(0);
    }
}