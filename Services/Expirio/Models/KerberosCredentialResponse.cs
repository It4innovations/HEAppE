using System.Text.Json.Serialization;

namespace HEAppE.Services.Expirio.Models;

public class KerberosCredentialResponse
{
    public string FileName { get; set; } = null!;
    public string Content { get; set; } = null!;
    [JsonPropertyName("preferredUsername")]
    public string? PreferredUsername { get; set; }
    public int Size { get; set; }
    public DateTime Timestamp { get; set; }
}