namespace EcoBO.Exceptions;

public sealed class BusinessRuleException : AppException
{
    public BusinessRuleException(string errorCode, string detail)
        : base(400, errorCode, "Business Rule Violation", detail)
    {
    }
}
