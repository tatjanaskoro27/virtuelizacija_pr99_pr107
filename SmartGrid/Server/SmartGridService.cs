using Common;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.ServiceModel;

namespace Server
{
	[ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Single)]
	public class SmartGridService : ISmartGridService, IDisposable
	{
		private readonly string storageRoot = ConfigurationManager.AppSettings["storagePath"] ?? "SmartGridStorage";
		private FileStream measurementsStream;
		private StreamWriter measurementsWriter;
		private FileStream rejectsStream;
		private StreamWriter rejectsWriter;
		private FileStream analyticsStream;
		private StreamWriter analyticsWriter;

		private string currentSessionId;
		private double fThreshold;
		private double pMaxThreshold;
		private double deviationPct;
		private double? lastFrequency;
		private double runningMean;
		private long count;
		private int written;
		private readonly object lockObject = new object();

		public event EventHandler<string> OnTransferStarted;
		public event EventHandler<string> OnSampleReceived;
		public event EventHandler<string> OnTransferCompleted;
		public event EventHandler<string> OnWarningRaised;

		public SmartGridService()
		{
			OnTransferStarted += (s, m) => Console.WriteLine($"[START] {m}");
			OnSampleReceived += (s, m) => Console.Write('.');
			OnTransferCompleted += (s, m) => Console.WriteLine($"\n[END] {m}");
			OnWarningRaised += (s, m) => 
			{
				Console.ForegroundColor = ConsoleColor.Red;
				Console.WriteLine($"\nALERT: {m}");
				Console.ResetColor();
			};
		}

		public Ack StartSession(StartSessionMeta meta)
		{
			lock (lockObject)
			{
				try
				{
					if (meta == null)
						return new Ack { Success = false, Message = "Meta is null", Status = "NACK" };

				// Validate thresholds
				if (meta.FThreshold <= 0)
					return new Ack { Success = false, Message = "FThreshold must be positive", Status = "NACK" };
				if (meta.PMaxThreshold <= 0)
					return new Ack { Success = false, Message = "PMaxThreshold must be positive", Status = "NACK" };
				if (meta.DeviationPercent <= 0 || meta.DeviationPercent > 100)
					return new Ack { Success = false, Message = "DeviationPercent must be between 0 and 100", Status = "NACK" };

				currentSessionId = string.IsNullOrWhiteSpace(meta.SessionId) ? Guid.NewGuid().ToString("N") : meta.SessionId;
				fThreshold = meta.FThreshold;
				pMaxThreshold = meta.PMaxThreshold;
				deviationPct = meta.DeviationPercent;

				string sessionDir = Path.Combine(storageRoot, currentSessionId);
				Directory.CreateDirectory(sessionDir);
				measurementsStream = new FileStream(Path.Combine(sessionDir, "measurements_session.csv"), FileMode.Create, FileAccess.Write, FileShare.Read);
				measurementsWriter = new StreamWriter(measurementsStream) { AutoFlush = true };
				rejectsStream = new FileStream(Path.Combine(sessionDir, "rejects.csv"), FileMode.Create, FileAccess.Write, FileShare.Read);
				rejectsWriter = new StreamWriter(rejectsStream) { AutoFlush = true };
				analyticsStream = new FileStream(Path.Combine(sessionDir, "analytics_alerts.csv"), FileMode.Create, FileAccess.Write, FileShare.Read);
				analyticsWriter = new StreamWriter(analyticsStream) { AutoFlush = true };
				
				measurementsWriter.WriteLine("Timestamp,Voltage,Current,PowerUsage,Frequency,FaultIndicator");
				rejectsWriter.WriteLine("Reason,Line");
				analyticsWriter.WriteLine("Timestamp,AlertType,Message,Value,Threshold");

				lastFrequency = null;
				runningMean = 0;
				count = 0;
				written = 0;

					OnTransferStarted?.Invoke(this, $"Session {currentSessionId} started at {meta.StartedAt:O}\nFolder: {sessionDir}");
					Console.WriteLine($"Session started successfully - measurementsWriter: {measurementsWriter != null}, rejectsWriter: {rejectsWriter != null}");
					return new Ack { Success = true, Message = "Session started", Status = "IN_PROGRESS" };
				}
				catch (Exception ex)
				{
					return new Ack { Success = false, Message = ex.Message, Status = "NACK" };
				}
			}
		}

		public Ack PushSample(SmartGridSample sample)
		{
			lock (lockObject)
			{
				try
				{
					if (measurementsWriter == null)
					{
						Console.WriteLine("\nSession not started - measurementsWriter is null");
						return new Ack { Success = false, Message = "Session not started", Status = "NACK" };
					}

				Console.WriteLine($"\nReceived sample: V={sample.Voltage:F2}V, I={sample.Current:F2}A, F={sample.Frequency:F2}Hz, P={sample.PowerUsage:F2}W");

				// Sanitize
				sample.Voltage = Math.Abs(sample.Voltage);
				sample.Current = Math.Abs(sample.Current);
				if (sample.PowerUsage <= 0) sample.PowerUsage = sample.Voltage * sample.Current;

				var valid = ValidateSample(sample, out string valError);
				if (!valid)
				{
					Console.WriteLine($"\nServer rejected sample: {valError}");
					Console.WriteLine($"Sample: V={sample.Voltage}, I={sample.Current}, F={sample.Frequency}, P={sample.PowerUsage}");
					rejectsWriter?.WriteLine(string.Join(",", valError.Replace(',', ';'), SerializeSample(sample)));
					return new Ack { Success = false, Message = valError, Status = "IN_PROGRESS" };
				}

				try
				{
					measurementsWriter.WriteLine(string.Join(",",
						sample.Timestamp.ToString("O"),
						sample.Voltage.ToString(CultureInfo.InvariantCulture),
						sample.Current.ToString(CultureInfo.InvariantCulture),
						sample.PowerUsage.ToString(CultureInfo.InvariantCulture),
						sample.Frequency.ToString(CultureInfo.InvariantCulture),
						sample.FaultIndicator));
					written++;
					if (written <= 3)
					{
						Console.WriteLine($"\nServer accepted sample {written}: V={sample.Voltage:F2}V, I={sample.Current:F2}A, F={sample.Frequency:F2}Hz");
					}
					if (written % 20 == 0) Console.Write(" ");
				}
				catch (Exception ioex)
				{
					rejectsWriter?.WriteLine(string.Join(",", ("WriteError: " + ioex.Message).Replace(',', ';'), SerializeSample(sample)));
					return new Ack { Success = false, Message = ioex.Message, Status = "IN_PROGRESS" };
				}

				// ===== ANALITIKA 1: Detekcija nagle promene frekvencije (ΔF) =====
				if (lastFrequency.HasValue)
				{
					double deltaF = sample.Frequency - lastFrequency.Value;
					if (Math.Abs(deltaF) > fThreshold)
					{
						string direction = deltaF > 0 ? "IZNAD očekivanog" : "ISPOD očekivanog";
						string message = $"FREQUENCY SPIKE: ΔF={deltaF:F3} Hz ({direction}) | Threshold: {fThreshold:F3} Hz";
						string csvMessage = $"FREQUENCY SPIKE ΔF={deltaF:F3} Hz ({direction}) Threshold={fThreshold:F3} Hz";
						OnWarningRaised?.Invoke(this, message);
						analyticsWriter?.WriteLine($"{sample.Timestamp:O},FrequencySpike,{csvMessage},{deltaF:F3},{fThreshold:F3}");
					}
				}
				lastFrequency = sample.Frequency;

				// ===== Running mean i ±25% odstupanje =====
				runningMean = ((runningMean * count) + sample.Frequency) / (count + 1);
				count++;
				double low = runningMean * (1 - deviationPct / 100.0);
				double high = runningMean * (1 + deviationPct / 100.0);
				if (sample.Frequency < low)
				{
					string message = $"OUT OF BAND: Frequency ISPOD očekivane vrednosti | F={sample.Frequency:F3} Hz < {low:F3} Hz (Mean: {runningMean:F3} Hz)";
					string csvMessage = $"OUT OF BAND Frequency ISPOD očekivane vrednosti F={sample.Frequency:F3} Hz < {low:F3} Hz Mean={runningMean:F3} Hz";
					OnWarningRaised?.Invoke(this, message);
					analyticsWriter?.WriteLine($"{sample.Timestamp:O},OutOfBandWarning,{csvMessage},{sample.Frequency:F3},{low:F3}");
				}
				else if (sample.Frequency > high)
				{
					string message = $"OUT OF BAND: Frequency IZNAD očekivane vrednosti | F={sample.Frequency:F3} Hz > {high:F3} Hz (Mean: {runningMean:F3} Hz)";
					string csvMessage = $"OUT OF BAND Frequency IZNAD očekivane vrednosti F={sample.Frequency:F3} Hz > {high:F3} Hz Mean={runningMean:F3} Hz";
					OnWarningRaised?.Invoke(this, message);
					analyticsWriter?.WriteLine($"{sample.Timestamp:O},OutOfBandWarning,{csvMessage},{sample.Frequency:F3},{high:F3}");
				}

				// ===== ANALITIKA 2: Detekcija preopterećenja (P = V × I) =====
				double p = sample.Voltage * sample.Current;
				if (p > pMaxThreshold)
				{
					string message = $"POWER SPIKE: P={p:F3}W IZNAD očekivanog | Threshold: {pMaxThreshold:F3}W | V={sample.Voltage:F3}V × I={sample.Current:F3}A";
					string csvMessage = $"POWER SPIKE P={p:F3}W IZNAD očekivanog Threshold={pMaxThreshold:F3}W V={sample.Voltage:F3}V x I={sample.Current:F3}A";
					OnWarningRaised?.Invoke(this, message);
					analyticsWriter?.WriteLine($"{sample.Timestamp:O},PowerSpike,{csvMessage},{p:F3},{pMaxThreshold:F3}");
				}

					OnSampleReceived?.Invoke(this, "sample");
					Console.WriteLine($"Sample {written} written successfully to file");
					return new Ack { Success = true, Message = "OK", Status = "IN_PROGRESS" };
				}
				catch (Exception ex)
				{
					rejectsWriter?.WriteLine(string.Join(",", ex.Message.Replace(',', ';'), SerializeSample(sample)));
					return new Ack { Success = false, Message = ex.Message, Status = "IN_PROGRESS" };
				}
			}
		}

		public Ack EndSession()
		{
			lock (lockObject)
			{
				if (measurementsWriter == null)
					return new Ack { Success = false, Message = "No active session", Status = "NACK" };

				Dispose();
				OnTransferCompleted?.Invoke(this, $"Session {currentSessionId} completed (written={written})");
				return new Ack { Success = true, Message = "Session completed", Status = "COMPLETED" };
			}
		}

		private static string SerializeSample(SmartGridSample s)
		{
			if (s == null) return "<null>";
			return $"{s.Timestamp:O},{s.Voltage},{s.Current},{s.PowerUsage},{s.Frequency},{s.FaultIndicator}";
		}

		private static bool ValidateSample(SmartGridSample s, out string error)
		{
			error = string.Empty;
			if (s == null) { error = "Sample is null"; return false; }
			
			// Validate Frequency
			if (double.IsNaN(s.Frequency) || double.IsInfinity(s.Frequency) || s.Frequency <= 0)
			{ error = $"Invalid Frequency: {s.Frequency}"; return false; }
			
			// Validate Voltage
			if (double.IsNaN(s.Voltage) || double.IsInfinity(s.Voltage) || s.Voltage < 0)
			{ error = $"Invalid Voltage: {s.Voltage}"; return false; }
			
			// Validate Current
			if (double.IsNaN(s.Current) || double.IsInfinity(s.Current) || s.Current < 0)
			{ error = $"Invalid Current: {s.Current}"; return false; }
			
			// Validate PowerUsage
			if (double.IsNaN(s.PowerUsage) || double.IsInfinity(s.PowerUsage) || s.PowerUsage < 0)
			{ error = $"Invalid PowerUsage: {s.PowerUsage}"; return false; }
			
			// Validate Timestamp - allow historical data
			if (s.Timestamp == default(DateTime))
			{ error = $"Invalid Timestamp: {s.Timestamp}"; return false; }
			
			Console.WriteLine($"Sample validation passed: V={s.Voltage:F2}, I={s.Current:F2}, F={s.Frequency:F2}, P={s.PowerUsage:F2}, T={s.Timestamp:O}");
			return true;
		}

		public void Dispose()
		{
			lock (lockObject)
			{
				try { measurementsWriter?.Flush(); measurementsWriter?.Dispose(); } catch { }
				try { measurementsStream?.Dispose(); } catch { }
				try { rejectsWriter?.Flush(); rejectsWriter?.Dispose(); } catch { }
				try { rejectsStream?.Dispose(); } catch { }
				try { analyticsWriter?.Flush(); analyticsWriter?.Dispose(); } catch { }
				try { analyticsStream?.Dispose(); } catch { }
				measurementsWriter = null; measurementsStream = null; rejectsWriter = null; rejectsStream = null;
				analyticsWriter = null; analyticsStream = null;
			}
		}
	}
}


