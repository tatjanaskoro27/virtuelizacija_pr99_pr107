using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace Common
{
	[DataContract]
	public class StartSessionMeta
	{
		[DataMember]
		public string SessionId { get; set; }

		[DataMember]
		public DateTime StartedAt { get; set; }

		[DataMember]
		public double FThreshold { get; set; }

		[DataMember]
		public double PMaxThreshold { get; set; }

		[DataMember]
		public double DeviationPercent { get; set; }
	}

	[DataContract]
	public class Ack
	{
		[DataMember]
		public bool Success { get; set; }

		[DataMember]
		public string Message { get; set; }

		[DataMember]
		public string Status { get; set; }
	}

	[ServiceContract]
	public interface ISmartGridService
	{
		[OperationContract]
		[FaultContract(typeof(CustomException))]
		Ack StartSession(StartSessionMeta meta);

		[OperationContract]
		[FaultContract(typeof(CustomException))]
		Ack PushSample(SmartGridSample sample);

		[OperationContract]
		[FaultContract(typeof(CustomException))]
		Ack EndSession();
	}
}


