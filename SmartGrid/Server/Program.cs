using Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using System.Text;
using System.Threading.Tasks;

namespace Server
{
    public class Program
    {
        static void Main(string[] args)
        {
            try
            {
                using (ServiceHost host = new ServiceHost(typeof(SmartGridService)))
                {
                    host.Open();

                    Console.WriteLine("=== Smart Grid Monitoring Service ===");
                    Console.WriteLine($"Service is running on: {host.BaseAddresses[0]}");
                    Console.WriteLine("Waiting for client connections...");
                    Console.WriteLine("Press any key to stop the service");
                    Console.WriteLine("=====================================");
                    
                    Console.ReadKey();

                    host.Close();
                }

                Console.WriteLine("Service is closed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error starting service: {ex.Message}");
                Console.WriteLine("Make sure port 4100 is not in use by another application");
            }
            
            Console.WriteLine("Press any key to exit...");
            Console.ReadKey();
        }
    }
}
