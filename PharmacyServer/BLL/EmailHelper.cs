using System;
using System.Net;
using System.Net.Mail;

namespace PharmacyServer.BLL
{
    public static class EmailHelper
    {
        public static void SendOtpEmail(string email, string otp)
        {
            string sender = Environment.GetEnvironmentVariable("PHARMACY_SMTP_USER");
            string password = Environment.GetEnvironmentVariable("PHARMACY_SMTP_PASSWORD");
            if (string.IsNullOrWhiteSpace(sender) || string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException("Server chưa cấu hình SMTP.");
            using (var smtp = new SmtpClient(Environment.GetEnvironmentVariable("PHARMACY_SMTP_HOST") ?? "smtp.gmail.com", 587))
            using (var mail = new MailMessage(sender, email, "Mã OTP nhà thuốc", "Mã xác nhận: " + otp + "\nCó hiệu lực trong 5 phút."))
            {
                smtp.Credentials = new NetworkCredential(sender, password);
                smtp.EnableSsl = true;
                smtp.Timeout = 8000;
                smtp.Send(mail);
            }
        }
    }
}
