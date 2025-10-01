using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Runtime.Serialization;

namespace Common
{
	[DataContract]
	public class SmartGridSample
	{
		[DataMember]
		public DateTime Timestamp { get; set; }

		[DataMember]
		public double Voltage { get; set; }

		[DataMember]
		public double Current { get; set; }

		[DataMember]
		public double PowerUsage { get; set; }

		[DataMember]
		public double Frequency { get; set; }

		[DataMember]
		public bool FaultIndicator { get; set; }

		public static bool TryParseCsv(string csvLine, out SmartGridSample sample, out string error)
		{
			sample = null;
			error = string.Empty;
			if (string.IsNullOrWhiteSpace(csvLine))
			{
				error = "Empty line";
				return false;
			}

			// Split tolerantno: ",", ";" ili tab, i ukloni navodnike
			string cleaned = csvLine.Replace("\"", "");
			string[] parts = cleaned.Split(new[] { ',', ';', '\t' }, StringSplitOptions.None);

			var ci = CultureInfo.InvariantCulture;
			DateTime ts = DateTime.UtcNow;
			double v = 0, i = 0, p = 0, f = 0;
			bool fault = false;

			bool parsed = false;
			// Primarni pokušaj: očekivani raspored kolona (Timestamp, Voltage, Current, Power, Frequency, Fault)
			if (parts.Length >= 5)
			{
				DateTime tmpTs;
				if (DateTime.TryParse(parts[0], ci, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out tmpTs)) ts = tmpTs; else ts = DateTime.UtcNow;
				double tmpV, tmpI;
				if (double.TryParse(parts[1], NumberStyles.Float, ci, out tmpV) &&
					double.TryParse(parts[2], NumberStyles.Float, ci, out tmpI))
				{
					v = tmpV; i = tmpI;
					// Power Usage (kolona 3)
					if (parts.Length >= 4 && double.TryParse(parts[3], NumberStyles.Float, ci, out p)) { } else p = v * i;
					// Frequency (kolona 4)
					if (parts.Length >= 5)
					{
						double tmpF;
						if (double.TryParse(parts[4], NumberStyles.Float, ci, out tmpF))
						{
							f = tmpF;
							parsed = true;
						}
					}
				}
				// Fault Indicator (kolona 5)
				if (parts.Length >= 6)
				{
					string fv = parts[5].Trim().ToLowerInvariant();
					if (fv == "1" || fv == "true" || fv == "yes" || fv == "y") fault = true;
					else if (fv == "0" || fv == "false" || fv == "no" || fv == "n") fault = false;
					else { double fn; if (double.TryParse(parts[5], NumberStyles.Float, ci, out fn)) fault = fn >= 1; }
				}
			}

			// Fallback: izvuci numeričke tokene redom i mapirati (Voltage, Current, Power, Frequency, Fault)
			if (!parsed)
			{
				var matches = Regex.Matches(cleaned, @"-?\d+(?:\.\d+)?");
				if (matches.Count >= 5)
				{
					// Prvi token često je napon, timestamp je često nenumerički u fajlu sa slike
					v = double.Parse(matches[0].Value, ci);
					i = double.Parse(matches[1].Value, ci);
					p = double.Parse(matches[2].Value, ci);
					f = double.Parse(matches[3].Value, ci);
					double faultNum = double.Parse(matches[4].Value, ci);
					fault = faultNum >= 1;
					ts = DateTime.UtcNow;
					parsed = true;
				}
			}

			if (!parsed)
			{
				error = $"Unable to parse line - found {parts.Length} parts, expected at least 5";
				return false;
			}

			sample = new SmartGridSample
			{
				Timestamp = ts,
				Voltage = v,
				Current = i,
				PowerUsage = p,
				Frequency = f,
				FaultIndicator = fault
			};
			return true;
		}
	}
}


