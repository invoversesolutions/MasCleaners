namespace MasCleaners.Configuration
{
    public class EmailConfig
    {
        public string Host { get; set; } = string.Empty;

        public int Port { get; set; } = 587;

        public string Username { get; set; } = string.Empty;

        public string Password { get; set; } = string.Empty;

        public string FromEmail { get; set; } = string.Empty;

        public string FromName { get; set; } = "MAS Cleaners";

        public bool EnableSsl { get; set; } = true;
    }
}