namespace EcoBO.Exceptions;

public sealed class ExternalServiceException : AppException
{
    public ExternalServiceException(string errorCode, string detail, Exception? innerException = null)
        : base(502, errorCode, "Bad Gateway", detail, innerException)
    {
    }
}
