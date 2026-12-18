using EcoBO.Common;

namespace EcoBO.Exceptions;

public sealed class ConflictException : AppException
{
    public ConflictException(string errorCode = ErrorCodes.CONFLICT, string detail = "Conflict.")
        : base(409, errorCode, "Conflict", detail)
    {
    }
}
