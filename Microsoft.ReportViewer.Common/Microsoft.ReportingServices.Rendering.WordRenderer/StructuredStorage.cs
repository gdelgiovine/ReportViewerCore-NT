using Microsoft.ReportingServices.Rendering.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Microsoft.ReportingServices.Rendering.WordRenderer
{
	internal static class StructuredStorage
	{
		private static readonly Guid SummaryInformationFormatId = new Guid("{F29F85E0-4FF9-1068-AB91-08002B27B3D9}");

		internal static bool CreateMultiStreamFile(Stream[] sources, string[] streamNames, string clsId, string author, string title, string comments, Stream output, bool forceInMemory)
		{
			List<CompoundFileWriter.StreamEntry> streams = new List<CompoundFileWriter.StreamEntry>(streamNames.Length + 1);
			for (int i = 0; i < streamNames.Length; i++)
			{
				streams.Add(new CompoundFileWriter.StreamEntry
				{
					Name = streamNames[i],
					Data = CompoundFileWriter.ReadAll(sources[i])
				});
			}
			streams.Add(new CompoundFileWriter.StreamEntry
			{
				Name = "\u0005SummaryInformation",
				Data = CreateSummaryInformation(title, author, comments)
			});
			CompoundFileWriter.Write(output, new Guid(clsId), streams);
			return true;
		}

		private static byte[] CreateSummaryInformation(string title, string author, string comments)
		{
			List<KeyValuePair<int, byte[]>> properties = new List<KeyValuePair<int, byte[]>>
			{
				new KeyValuePair<int, byte[]>(1, CodepageProperty())
			};
			AddStringProperty(properties, 2, title);
			AddStringProperty(properties, 4, author);
			AddStringProperty(properties, 6, comments);
			int sectionSize = 8 + properties.Count * 8;
			foreach (KeyValuePair<int, byte[]> property in properties)
			{
				sectionSize += property.Value.Length;
			}
			byte[] stream = new byte[48 + sectionSize];
			LittleEndian.PutUShort(stream, 0, 0xFFFE);
			LittleEndian.PutUShort(stream, 2, 0);
			LittleEndian.PutInt(stream, 4, 0);
			LittleEndian.PutInt(stream, 24, 1);
			byte[] formatId = SummaryInformationFormatId.ToByteArray();
			Buffer.BlockCopy(formatId, 0, stream, 28, formatId.Length);
			LittleEndian.PutInt(stream, 44, 48);
			LittleEndian.PutInt(stream, 48, sectionSize);
			LittleEndian.PutInt(stream, 52, properties.Count);
			int valueOffset = 8 + properties.Count * 8;
			for (int i = 0; i < properties.Count; i++)
			{
				LittleEndian.PutInt(stream, 56 + i * 8, properties[i].Key);
				LittleEndian.PutInt(stream, 60 + i * 8, valueOffset);
				Buffer.BlockCopy(properties[i].Value, 0, stream, 48 + valueOffset, properties[i].Value.Length);
				valueOffset += properties[i].Value.Length;
			}
			return stream;
		}

		private static void AddStringProperty(List<KeyValuePair<int, byte[]>> properties, int propertyId, string value)
		{
			if (string.IsNullOrEmpty(value))
			{
				return;
			}
			byte[] text = Encoding.Unicode.GetBytes(value);
			int size = 8 + text.Length + 2;
			int padded = (size + 3) & ~3;
			byte[] property = new byte[padded];
			LittleEndian.PutInt(property, 0, 31);
			LittleEndian.PutInt(property, 4, text.Length + 2);
			Buffer.BlockCopy(text, 0, property, 8, text.Length);
			properties.Add(new KeyValuePair<int, byte[]>(propertyId, property));
		}

		private static byte[] CodepageProperty()
		{
			byte[] property = new byte[8];
			LittleEndian.PutInt(property, 0, 2);
			LittleEndian.PutShort(property, 4, 1252);
			return property;
		}
	}
}
