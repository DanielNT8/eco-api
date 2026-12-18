namespace EcoBO.Exceptions;

public abstract class AppException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }
    public string Title { get; }

    protected AppException(int statusCode, string errorCode, string title, string detail, Exception? innerException = null)
        : base(detail, innerException)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        Title = title;
    }
}
