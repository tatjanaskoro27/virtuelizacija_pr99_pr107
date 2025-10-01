using Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using System.Text;
using System.Threading.Tasks;
using System.Globalization;
using System.IO;
using System.Configuration;

namespace Client
{
    public class Program
    {
        static void Main(string[] args)
        {
            ChannelFactory<ISmartGridService> sgFactory = null;
            ISmartGridService smartProxy = null;
            
            try
            {
                sgFactory = new ChannelFactory<ISmartGridService>("SmartGrid");
                smartProxy = sgFactory.CreateChannel();
                
                // Test connection
                Console.WriteLine("Testing connection to Smart Grid service...");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to connect to Smart Grid service: {ex.Message}");
                Console.WriteLine("Make sure the Server is running on localhost:4100");
                Console.ReadKey();
                return;
            }

            // SmartGrid demo
            // tacka5
            Console.WriteLine("Unesi putanju do CSV fajla (Enter = ./Client/Dataset/smartgrid.csv):");
            string path = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(path))
            {
                // 1) bin/Debug/.../Dataset/smartgrid.csv (auto-copy from project)
                string binDataset = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dataset", "smartgrid.csv");
                // 2) project folder Client/Dataset/smartgrid.csv (when running from IDE)
                string projDataset = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "Client", "Dataset", "smartgrid.csv");
                path = File.Exists(binDataset) ? binDataset : projDataset;

                if (!File.Exists(path))
                {
                    // Pokušaj da nadješ smart_grid_dataset.csv (ne rejects fajlove)
                    string binDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dataset");
                    string projDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "Client", "Dataset");
                    string found = null;
                    
                    // Prvo traži smart_grid_dataset.csv
                    if (Directory.Exists(binDir))
                    {
                        string smartGridFile = Path.Combine(binDir, "smart_grid_dataset.csv");
                        if (File.Exists(smartGridFile)) found = smartGridFile;
                    }
                    if (found == null && Directory.Exists(projDir))
                    {
                        string smartGridFile = Path.Combine(projDir, "smart_grid_dataset.csv");
                        if (File.Exists(smartGridFile)) found = smartGridFile;
                    }
                    
                    // Ako nema smart_grid_dataset.csv, traži bilo koji CSV koji nije rejects
                    if (found == null && Directory.Exists(binDir))
                    {
                        var files = Directory.GetFiles(binDir, "*.csv")
                            .Where(f => !Path.GetFileName(f).StartsWith("rejects_"))
                            .ToArray();
                        if (files.Length > 0) found = files[0];
                    }
                    if (found == null && Directory.Exists(projDir))
                    {
                        var files = Directory.GetFiles(projDir, "*.csv")
                            .Where(f => !Path.GetFileName(f).StartsWith("rejects_"))
                            .ToArray();
                        if (files.Length > 0) found = files[0];
                    }
                    if (found != null)
                    {
                        path = found;
                    }
                }
            }

            // Ako i dalje ne postoji, traži korisnika u petlji
            while (!File.Exists(path))
            {
                Console.WriteLine("CSV nije pronađen. Unesi punu putanju do .csv fajla:");
                path = Console.ReadLine();
                if (string.IsNullOrWhiteSpace(path))
                {
                    Console.WriteLine("Putanja prazna. Pokušaj ponovo.");
                    continue;
                }
            }

            var meta = new StartSessionMeta
            {
                SessionId = Guid.NewGuid().ToString("N"),
                StartedAt = DateTime.UtcNow,
                FThreshold = double.Parse(ConfigurationManager.AppSettings["F_threshold"] ?? "0.5", CultureInfo.InvariantCulture),
                PMaxThreshold = double.Parse(ConfigurationManager.AppSettings["P_max_threshold"] ?? "10000", CultureInfo.InvariantCulture),
                DeviationPercent = double.Parse(ConfigurationManager.AppSettings["DeviationPercent"] ?? "25", CultureInfo.InvariantCulture)
            };

            try
            {
                var ack = smartProxy.StartSession(meta);
                Console.WriteLine($"SmartGrid session: {ack.Status}");
                if (!ack.Success)
                {
                    Console.WriteLine($"Error: {ack.Message}");
                    return;
                }

                int sent = 0;
                int successful = 0;
                int failed = 0;
                Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dataset"));
                string rejects = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dataset", $"rejects_client_{meta.SessionId}.csv");
                
                Console.WriteLine($"Reading from: {path}");
                Console.WriteLine($"File exists: {File.Exists(path)}");
                Console.WriteLine("Sending samples...");
                Console.WriteLine($"Thresholds: F_threshold={meta.FThreshold}, P_max_threshold={meta.PMaxThreshold}, Deviation={meta.DeviationPercent}%");
                Console.WriteLine("Watch for ALERTS in Server console! 🚨");
                
                using (var reader = new CsvSampleReader(path, rejects))
                {
                    while (sent < 100 && reader.TryReadNext(out var sample))
                    {
                        var resp = smartProxy.PushSample(sample);
                        sent++;
                        if (resp.Success)
                            successful++;
                        else
                        {
                            failed++;
                            if (failed <= 3)
                            {
                                Console.WriteLine($"\nClient received failure: {resp.Message}");
                            }
                        }
                        
                        if (sent % 10 == 0)
                            Console.Write($"\rSent: {sent}, Success: {successful}, Failed: {failed}");
                    }
                    Console.WriteLine($"\nAccepted={reader.AcceptedCount} Rejected={reader.RejectedCount}");
                }
                var end = smartProxy.EndSession();
                Console.WriteLine($"\nSmartGrid session finished: {end.Status}");
                Console.WriteLine($"Total sent: {sent}, Successful: {successful}, Failed: {failed}");
                if (sent == 0)
                {
                    Console.WriteLine("Nije poslat nijedan uzorak. Proveri format CSV-a ili putanju.");
                }
            }
            catch (FaultException<CustomException> ex)
            {
                Console.WriteLine($"SmartGrid ERROR: {ex.Detail.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Neočekivana greška: {ex.Message}");
            }

            finally
            {
                try
                {
                    if (smartProxy is ICommunicationObject commObj)
                        commObj.Close();
                    sgFactory?.Close();
                }
                catch { }
            }

            Console.WriteLine("\nPritisni bilo koji taster za izlaz...");
            Console.ReadKey();
        }
    }
}
