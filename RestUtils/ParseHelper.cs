using System;
using System.Net;
using HEAppE.Exceptions.AbstractTypes;
using Newtonsoft.Json;
using RestSharp;

namespace HEAppE.RestUtils;

public static class ParseHelper
{
    /// <summary>
    ///     Tries to deserialize the REST response content to given type. If deserialization or request fails the exception is
    ///     thrown.
    /// </summary>
    /// <param name="response">REST response.</param>
    /// <param name="successStatusCode">Expected HTTP code of response.</param>
    /// <typeparam name="TParseResult">Type of the response object.</typeparam>
    /// <typeparam name="TExceptionType">Type of the exception to be thrown.</typeparam>
    /// <returns>Parsed object.</returns>
    /// <exception cref="ExternalException">Is thrown when response is failed or JsonConvert.DeserializeObject fails.</exception>
    public static TParseResult ParseJsonOrThrow<TParseResult, TExceptionType>(RestResponse response,
        HttpStatusCode successStatusCode)
        where TExceptionType : ExternalException
    {
        if (response.StatusCode == successStatusCode && response.ErrorException == null)
            try
            {
                return JsonConvert.DeserializeObject<TParseResult>(response.Content);
            }
            catch (JsonSerializationException serializationException)
            {
                var exception = (ExternalException)Activator.CreateInstance(typeof(TExceptionType),
                    "JsonDeserializationException",
                    serializationException);
                exception.Details = $"Failed to deserialize response from external service. Content: {DescribeContent(response.Content)}";
                throw exception;
            }

        var errException = (ExternalException)Activator.CreateInstance(typeof(TExceptionType),
            response.ErrorException?.Message ?? $"Request to external service failed with status code {response.StatusCode}.",
            response.ErrorException);
        errException.Details = $"Status code: {response.StatusCode}. Content: {DescribeContent(response.Content)}";
        throw errException;
    }

    private const int MaxDetailsContentLength = 1024;

    /// <summary>
    ///     The response of an external service can hold tokens or credentials, so only a redacted and
    ///     shortened copy is kept in the exception details. The details are meant for the log.
    /// </summary>
    private static string DescribeContent(string content)
    {
        var redacted = SensitiveDataRedactor.RedactBody(content) ?? string.Empty;
        return redacted.Length <= MaxDetailsContentLength
            ? redacted
            : redacted[..MaxDetailsContentLength] + "... (truncated)";
    }
}
