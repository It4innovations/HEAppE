using System;
using FluentValidation;

namespace HEAppE.ExtModels.General;

public static class ValidatorExtensions
{
    public static IRuleBuilder<T, string> IsCorrectAddress<T>(this IRuleBuilder<T, string> ruleBuilder,
        int maximumLength = 255)
    {
        var options = ruleBuilder
            .NotEmpty()
            .MaximumLength(maximumLength)
            .Matches(@"[^a-zA-Z0-9_\-\ \\\/\.\~]+");

        return options;
    }
}