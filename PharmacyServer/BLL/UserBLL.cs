using PharmacyServer.DAL;
using SharedModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web;

namespace PharmacyServer.BLL
{
    public class UserBLL
    {
        private readonly UserDAL userDal = new UserDAL();

        public void EnsureAdmin()
        {
            if (userDal.GetUserByUserName("admin") == null)
            {
                string hashed = SecurityHelper.HashPassword("123456");
                userDal.InsertUser("admin", "admin@gmail.com", hashed, "Admin");
            }
        }

        public AuthResult Login(string username, string password)
        {
            if (String.IsNullOrWhiteSpace(username) || String.IsNullOrWhiteSpace(password))
            {
                return new AuthResult { Success = false, Message = "Vui lòng nhập đầy đủ tên đăng nhập và mật khẩu." };
            }

            UserDTO user = userDal.GetUserByUserName(username.Trim());

            if (user == null || !SecurityHelper.VerifyPassword(password, user.PasswordHash))
            {
                return new AuthResult { Success = false, Message = "Sai tên đăng nhập hoặc mật khẩu." };

            }

            if (!user.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            {
                return new AuthResult { Success = false, Message = "Tài khoản của bạn đã bị khóa." };
            }

            user.PasswordHash = null;
            return new AuthResult { Success = true, Message = "Đăng nhập thành công.", User = user };
        }

        public AuthResult Register(string username, string email, string password, string comfirmPassword)
        {
            if (String.IsNullOrWhiteSpace(username) || String.IsNullOrWhiteSpace(email) || String.IsNullOrWhiteSpace(password))
            {
                return new AuthResult { Success = false, Message = "Vui lòng nhập đầy đủ thông tin." };
            }

            if (password.Length < 6)
            {
                return new AuthResult { Success = false, Message = "Mật khẩu phải có ít nhất sáu chữ số." };
            }

            if (password != comfirmPassword)
            {
                return new AuthResult { Success = false, Message = "Mật khẩu xác nhận không khớp!" };
            }

            if (userDal.IsUserNameOrEmailExists(username.Trim(), email.Trim()))
            {
                return new AuthResult { Success = false, Message = "Tên đăng nhập hoặc Email đã tồn tại." };
            }

            string passwordHash = SecurityHelper.HashPassword(password);
            bool created = userDal.InsertUser(username.Trim(), email.Trim(), passwordHash, "Cashier");

            return created
                ? new AuthResult { Success = true, Message = "Đăng ký tài khoản thành công!" }
                : new AuthResult { Success = false, Message = "Đăng ký thất bại, vui lòng thử lại" };
        }

        public AuthResult SendForgotPasswordOtp(string email)
        {
            if (String.IsNullOrWhiteSpace(email))
            {
                return new AuthResult { Success = false, Message = "Vui lòng nhập email!" };
            }

            string otp = new Random().Next(100000, 999999).ToString();
            if(!userDal.SaveResetOtp(email.Trim(), otp))
            {
                return new AuthResult { Success = false, Message = "Email không tồn tại trong hệ thống!" };
            }

            try
            {
                EmailHelper.SendOtpEmail(email.Trim(), otp.Trim());
                return new AuthResult { Success = true, Message = "Mã OTP đã được gửi đến email của bạn!" };
            }
            catch (Exception ex)
            {
                return new AuthResult { Success = false, Message = "Lỗi gủi email: " + ex.Message };
            }
        }

        public AuthResult VerifyOTP(string email, string otp)
        {
            if(String.IsNullOrWhiteSpace(otp))
            {
                return new AuthResult { Success = false, Message = "Vui lòng nhập mã OTP" };
            }

            if (otp.Length != 6 || !otp.All(char.IsDigit))
            {
                return new AuthResult { Success = false, Message = "Mã OTP không đúng định dạng!" };
            }

            bool verify = userDal.VerifyOtp(email.Trim(), otp.Trim());
            return verify 
                ? new AuthResult { Success = true}
                : new AuthResult { Success = false, Message = "Mã OTP không đúng!" };
        }

        public AuthResult ResetPassword(string email, string newPassword, string comfirmPassword)
        {
            if (String.IsNullOrWhiteSpace(newPassword))
            {
                return new AuthResult { Success = false, Message = "Vui lòng nhập mật khẩu" };
            }
            if(newPassword.Length < 6)
            {
                return new AuthResult { Success = false, Message = "Mật khẩu phải có ít nhất sáu ký tự" };
            }

            if(newPassword != comfirmPassword)
            {
                return new AuthResult { Success = false, Message = "Mật khẩu xác nhận không khớp!" };
            }

            string newPasswordHash = SecurityHelper.HashPassword(newPassword);
            bool updated = userDal.ResetPasswordWithOtp(email.Trim(), newPasswordHash);

            return updated
                ? new AuthResult { Success = true, Message = "Đổi mật khẩu thành công!" }
                : new AuthResult { Success = false, Message = "Mã OTP không đúng hoặc đã hết hạn!" };
        }
    }
}