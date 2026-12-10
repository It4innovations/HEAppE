using HEAppE.Utils.Validation;

namespace HEAppE.RestApi.InputValidator;

public class PathValidator : AbstractValidator
{
    private readonly bool _mustBeRelative;

    /// <param name="validationObj">Path to validate</param>
    /// <param name="mustBeRelative">
    ///     True for paths supplied by API users that are resolved inside a job directory; false for
    ///     base paths from cluster/project configuration, which may be absolute or start with "~" or "$".
    /// </param>
    public PathValidator(object validationObj, bool mustBeRelative = false) : base(validationObj)
    {
        _mustBeRelative = mustBeRelative;
    }

    public override ValidationResult Validate()
    {
        var message = string.Empty;
        if (_validationObject is string validationObject)
        {
            if (ContainsIllegalCharactersForPath(validationObject))
                message = "Path contains some illegal characters";
            else if (_mustBeRelative && !RemotePathGuard.IsSafeRelativePath(validationObject))
                message = "Path must be relative and must not contain \"..\" segments";
        }

        return new ValidationResult(string.IsNullOrEmpty(message), message);
    }
}