using EcoBO.Common;

namespace EcoBO.Exceptions;

public sealed class NotFoundException : AppException
{
    public NotFoundException(string errorCode = ErrorCodes.RESOURCE_NOT_FOUND, string detail = "Resource not found.")
        : base(404, errorCode, "Resource Not Found", detail)
    {
    }
}
