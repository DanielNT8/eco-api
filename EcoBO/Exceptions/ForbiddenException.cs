using EcoBO.Common;

namespace EcoBO.Exceptions;

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(
        string errorCode = ErrorCodes.AUTH_FORBIDDEN,
        string detail = "You do not have permission to access this resource.",
        Exception? innerException = null)
        : base(403, errorCode, "Forbidden", detail, innerException)
    {
    }
}
