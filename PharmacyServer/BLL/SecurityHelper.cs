using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace PharmacyServer.BLL
{
    public static class SecurityHelper
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        private const int Iteration = 600000;

        public static string HashPassword(string rawPassword)
        {
            using (var pbkdf2 = new Rfc2898DeriveBytes(rawPassword, SaltSize, Iteration, HashAlgorithmName.SHA256))
            {
                byte[] salt = pbkdf2.Salt;
                byte[] hash = pbkdf2.GetBytes(HashSize);

                return $"PBKDF2${Iteration}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
            }
        }

        public static bool VerifyPassword(string rawPassword, string storedHash)
        {
            if (String.IsNullOrWhiteSpace(storedHash))
            {
                return false;
            }

            string[] parts = storedHash.Split('$');
            if (parts.Length != 4 || parts[0] != "PBKDF2")
            {
                return false;
            }

            if (!int.TryParse(parts[1], out int iterations))
            {
                return false;
            }

            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expectedHash = Convert.FromBase64String(parts[3]);

            using (var pbkdf2 = new Rfc2898DeriveBytes(rawPassword, salt, iterations, HashAlgorithmName.SHA256))
            {
                byte[] atulHash = pbkdf2.GetBytes(expectedHash.Length);
                return FixedTimeEquals(expectedHash, atulHash);
            }
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if(a.Length != b.Length)
            {
                return false;
            }
            int diff = 0;
            for(int i = 0; i < a.Length; i++)
            {
                diff |= a[i]^b[i];
            }
            return diff == 0;
        }
    }

}
