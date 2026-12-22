namespace SshCaAPI.Configuration
{
    public class SshCaSettings
    {
        /// <summary>
        ///     Client base URI
        /// </summary>
        public static string BaseUri { get; set; } = "http://localhost";
        
        /// <summary>
        ///    Use certificate authority for authentication
        /// </summary>
        
        public static bool UseCertificateAuthorityForAuthentication { get; set; } = false;
        
        public static bool UsePosixAccountFromCertificate { get; set; } = true;

        /// <summary>
        ///     Generate an Ed25519 key pair for each user in memory instead of using a stored key. The key
        ///     is signed by the certificate authority and discarded when the connections of the user are
        ///     closed. Requires <see cref="UseCertificateAuthorityForAuthentication" />.
        /// </summary>
        public static bool UseEphemeralKeys { get; set; } = false;

        /// <summary>
        ///     Certification authority name
        /// </summary>
        public static string CAName { get; set; } = string.Empty;

        /// <summary>
        ///     Client authentication token (only used for testing purpose)
        /// </summary>
        public static string? Token { get; set; }

        /// <summary>
        ///     Client connection timeout in seconds
        /// </summary>
        public static double ConnectionTimeoutInSeconds { get; set; } = 15;
    }
}
