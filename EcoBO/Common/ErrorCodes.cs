namespace EcoBO.Common;

public static class ErrorCodes
{
    public const string VALIDATION_FAILED = "VALIDATION_FAILED";
    public const string AUTH_UNAUTHORIZED = "AUTH_UNAUTHORIZED";
    public const string AUTH_FORBIDDEN = "AUTH_FORBIDDEN";
    public const string RESOURCE_NOT_FOUND = "RESOURCE_NOT_FOUND";
    public const string CONFLICT = "CONFLICT";
    public const string INTERNAL_SERVER_ERROR = "INTERNAL_SERVER_ERROR";

    public const string CONTACT_NOT_FOUND = "CONTACT_NOT_FOUND";
    public const string FEEDBACK_NOT_FOUND = "FEEDBACK_NOT_FOUND";
    public const string POST_NOT_FOUND = "POST_NOT_FOUND";

    public const string EVENT_NOT_FOUND = "EVENT_NOT_FOUND";
    public const string EVENT_INVALID_DATE_RANGE = "EVENT_INVALID_DATE_RANGE";
    public const string EVENT_IN_THE_PAST = "EVENT_IN_THE_PAST";
    public const string EVENT_NOT_PUBLISHED = "EVENT_NOT_PUBLISHED";
    public const string EVENT_ENDED = "EVENT_ENDED";
    public const string EVENT_FULL = "EVENT_FULL";
    public const string EVENT_ALREADY_REGISTERED = "EVENT_ALREADY_REGISTERED";

    public const string DONATION_INVALID_AMOUNT = "DONATION_INVALID_AMOUNT";
    public const string PAYMENT_CREATION_FAILED = "PAYMENT_CREATION_FAILED";

    public const string MEDIA_FILE_REQUIRED = "MEDIA_FILE_REQUIRED";
    public const string MEDIA_INVALID_FILE_TYPE = "MEDIA_INVALID_FILE_TYPE";
    public const string MEDIA_FILE_TOO_LARGE = "MEDIA_FILE_TOO_LARGE";
    public const string MEDIA_UPLOAD_FAILED = "MEDIA_UPLOAD_FAILED";
}
