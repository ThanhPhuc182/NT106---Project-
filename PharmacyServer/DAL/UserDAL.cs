using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SharedModels;
using System.Data.SqlClient;
using System.Web;
using System.Security.Cryptography.X509Certificates;

namespace PharmacyServer.DAL
{
    public class UserDAL
    {
        public UserDTO GetUserByUserName(string userName)
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT id, username, email, password, role, status
                            FROM users
                            WHERE username = @username";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@username", userName);
                    
                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new UserDTO
                            {
                                Id = Convert.ToInt32(reader["id"]),
                                Username = reader["username"].ToString(),
                                PasswordHash = reader["password"].ToString(),
                                Email = reader["email"].ToString(),
                                Role = reader["role"].ToString(),
                                Status = reader["status"].ToString(),
                            };
                        }
                    }
                }
            }
            return null;
        }

        public bool IsUserNameOrEmailExists(string userName, string Email)
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT COUNT(1) FROM users WHERE username = @username OR email = @email";

                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@username", userName);
                    cmd.Parameters.AddWithValue("@email", Email);
                    return (int)cmd.ExecuteScalar() > 0;
                }
            }
        }

        public bool InsertUser(string userName, string Email, string PasswordHash, string Role = "Cashier")
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                string sql = @"INSERT INTO users (username, email, password, role, status, date_register)
                            VALUES (@username, @email, @password, @role, 'Active', CAST(GETDATE() AS DATE))";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@username", userName);
                    cmd.Parameters.AddWithValue("@email", Email);
                    cmd.Parameters.AddWithValue("password", PasswordHash);
                    cmd.Parameters.AddWithValue("role", Role);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        public bool SaveResetOtp(string Email, string Otp)
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                string sql = @"UPDATE users
                            SET reset_otp = @otp, otp_expiry = DATEADD(MINUTE, 5, GETDATE())
                            WHERE email = @email";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@otp", Otp);
                    cmd.Parameters.AddWithValue("@email", Email);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        public bool VerifyOtp(string Email, string otp)
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                String sql = @"SELECT COUNT(1) FROM users WHERE email = @Email AND reset_otp = @otp AND otp_expiry >= GETDATE()";
                using (SqlCommand cmd = new SqlCommand(sql,conn))
                {
                    cmd.Parameters.AddWithValue("@Email", Email);
                    cmd.Parameters.AddWithValue("@otp", otp);
                    return(int)cmd.ExecuteScalar() > 0;
                }
            }
        }

        public bool ResetPasswordWithOtp(string Email, string newPassword)
        {
            using (SqlConnection conn = DbConnection.GetConnection())
            {
                conn.Open();
                    string sql = @"UPDATE users
                            SET password = @newpassword, reset_otp = NULL, otp_expiry = NULL
                            WHERE email = @email AND reset_otp IS NOT NULL";
                    using (SqlCommand cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@newpassword", newPassword);
                        cmd.Parameters.AddWithValue("@email", Email);
                        return cmd.ExecuteNonQuery() > 0;
                    }
            }
        }
    }
}
