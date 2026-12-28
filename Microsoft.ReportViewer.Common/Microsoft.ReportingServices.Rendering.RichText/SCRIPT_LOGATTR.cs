namespace Microsoft.ReportingServices.Rendering.RichText
{
	internal struct SCRIPT_LOGATTR
	{
		private byte m_value;

        internal static SCRIPT_LOGATTR Managed(bool whiteSpace, bool softBreak)
        {
            return new SCRIPT_LOGATTR { m_value = (byte)((whiteSpace ? 2 : 0) | (softBreak ? 1 : 0)) };
        }

		internal bool IsWhiteSpace => ((m_value >> 1) & 1) > 0;

		internal bool IsSoftBreak => (m_value & 1 & 1) > 0;
	}
}

