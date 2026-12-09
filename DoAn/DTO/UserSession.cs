using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SharedModels;

namespace PharmacyClient.DTO
{
    public static class UserSession
    {
        public static UserDTO UserCurrent { get; set; }

        public static void Clear()
        {
            UserCurrent = null;
        }
    }
}
