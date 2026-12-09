using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Net.Mail;
using System.Net;

namespace PharmacyServer.BLL
{
    public static class EmailHelper
    {
        public static void SendOtpEmail(string Email, string otp)
        {
            string senderEmail = "25522031@gm.uit.edu.vn";
            string appPassword = "fxbg adzt mhmb xxro";

            using (SmtpClient smtp = new SmtpClient("smtp.gmail.com", 587))
            {
                smtp.Credentials = new NetworkCredential(senderEmail, appPassword);
                smtp.EnableSsl = true;

                MailMessage mail = new MailMessage(
                    senderEmail,
                    Email,
                    "Mã OTP khôi phục mật khẩu",
                    $"Mã xác nhận của bạn là: {otp}\nCó hiệu lực trong vòng 5 phút");

                smtp.Send(mail);
            }

        }
    }
}
