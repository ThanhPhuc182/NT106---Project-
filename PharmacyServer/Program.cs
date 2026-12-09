using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyServer
{
    internal static class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.Title = "Pharmacy TCP Server";
            var server = new ServerEngine();
            server.Start(15000);
            Console.ReadLine();
        }
    }
}
