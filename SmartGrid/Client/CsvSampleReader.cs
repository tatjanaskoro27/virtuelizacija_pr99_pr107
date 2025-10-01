using Common;
using System;
using System.Globalization;
using System.IO;

namespace Client
{
	public class CsvSampleReader : IDisposable
	{
		private readonly FileStream fileStream;
		private readonly StreamReader reader;
		private readonly StreamWriter rejectWriter;
		private bool headerChecked = false;
		public int AcceptedCount { get; private set; }
		public int RejectedCount { get; private set; }

		public CsvSampleReader(string csvPath, string rejectLogPath)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(rejectLogPath));
			fileStream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.Read);
			reader = new StreamReader(fileStream);
			rejectWriter = new StreamWriter(new FileStream(rejectLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite));
			rejectWriter.WriteLine("Reason,Line");
		}

		public bool TryReadNext(out SmartGridSample sample)
		{
			sample = null;
			while (true)
			{
				string line = reader.ReadLine();
				if (line == null) return false;

				// Prvi red može biti header – proveri samo jednom
				if (!headerChecked)
				{
					headerChecked = true;
					var low = line.ToLowerInvariant();
					if (low.Contains("timestamp") && (low.Contains("voltage") || low.Contains("current") || low.Contains("frequency")))
					{
						continue; // preskoči header
					}
				}

				if (SmartGridSample.TryParseCsv(line, out sample, out var error))
				{
					AcceptedCount++;
					// Debug info za prve nekoliko uspešnih
					if (AcceptedCount <= 3)
					{
						Console.WriteLine($"\nAccepted line {AcceptedCount}: V={sample.Voltage:F2}V, I={sample.Current:F2}A, F={sample.Frequency:F2}Hz");
					}
					return true;
				}

				// loguj i nastavi čitanje
				rejectWriter.WriteLine(string.Join(",", error.Replace(',', ';'), line.Replace(',', ';')));
				rejectWriter.Flush();
				RejectedCount++;
				
				// Debug info za prve nekoliko grešaka
				if (RejectedCount <= 5)
				{
					Console.WriteLine($"\nRejected line {RejectedCount}: {error}");
					Console.WriteLine($"Line preview: {line.Substring(0, Math.Min(100, line.Length))}...");
					Console.WriteLine($"Parts count: {line.Split(',').Length}");
				}
			}
		}

		public void Dispose()
		{
			try { reader?.Dispose(); } catch { }
			try { fileStream?.Dispose(); } catch { }
			try { rejectWriter?.Flush(); rejectWriter?.Dispose(); } catch { }
		}
	}
}


