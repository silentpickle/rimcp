namespace RiMCP
{
    // The HTTP statuses the bridge answers with, by name. In the root namespace so every part of the mod sees them.
    internal static class HttpStatus
    {
        public const int Ok = 200;
        public const int BadRequest = 400;
        public const int Unauthorized = 401;
        public const int Forbidden = 403;
        public const int NotFound = 404;
        public const int MethodNotAllowed = 405;
        public const int Conflict = 409;
        public const int PayloadTooLarge = 413;
        public const int TooManyRequests = 429;
        public const int InternalServerError = 500;
        public const int NotImplemented = 501;
        public const int ServiceUnavailable = 503;
        public const int GatewayTimeout = 504;
    }
}
