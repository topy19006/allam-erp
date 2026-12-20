namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// Public key only. The RSA private key is never in the application, the repository or the cloud;
/// it lives with the license issuer (LicenseTool).
/// </summary>
public static class LicenseKeys
{
    public const string PublicKeyPem = """
-----BEGIN PUBLIC KEY-----
MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA5UtMrAvaWELfMOL092HP
CRkxGSlaSq1t00VPiubqN0Shk58tJ0vnZoNLoNy5Wa0Hy1W4bOORkX3PQXisGnEB
MBynpHpfRc034TaXfjchMTkxGqz8pQWv1eUHtKE/PNEfTOyNcGrinBBQJP3kTgYX
zgQhJHJAwRsmzGdyAaXS5IG6l2m6cXkhm+oYE5NUxtEIMRHUqrzeaNUy1CY49K7R
j5Vyd+L2h3TsfYiPKa6MMdcMxSlDRCY3jz/iiA2OBVg6tLARHSeI/qp51FgPcjSA
XSm4dChApL6rF4VgxvN09btsn57UYvcGT4lTomTt4/wvI7khzU11jbT9fRMReOJD
jQIDAQAB
-----END PUBLIC KEY-----
""";
}
