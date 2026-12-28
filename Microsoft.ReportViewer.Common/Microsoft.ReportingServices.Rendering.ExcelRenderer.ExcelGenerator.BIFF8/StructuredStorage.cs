using Microsoft.ReportingServices.Rendering.Utilities;
using System;
using System.Collections.Generic;
using System.IO;

namespace Microsoft.ReportingServices.Rendering.ExcelRenderer.ExcelGenerator.BIFF8
{
	internal static class StructuredStorage
	{
		internal static bool CreateSingleStreamFile(Stream source, string streamName, string clsId, Stream output, bool forceInMemory)
		{
			List<CompoundFileWriter.StreamEntry> streams = new List<CompoundFileWriter.StreamEntry>
			{
				new CompoundFileWriter.StreamEntry
				{
					Name = streamName,
					Data = CompoundFileWriter.ReadAll(source)
				}
			};
			CompoundFileWriter.Write(output, new Guid(clsId), streams);
			return true;
		}
	}
}
