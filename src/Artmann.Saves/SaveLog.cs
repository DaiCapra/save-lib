using System;

namespace Artmann.Saves
{
    // Where the library's messages go. A sink left null drops its messages.
    public sealed class SaveLog
    {
        public static readonly SaveLog Silent = new SaveLog();

        public Action<string> Info { get; set; }
        public Action<string> Warning { get; set; }
        public Action<string> Error { get; set; }

        public void WriteInfo(string message)
        {
            Info?.Invoke(message);
        }

        public void WriteWarning(string message)
        {
            Warning?.Invoke(message);
        }

        public void WriteError(string message)
        {
            Error?.Invoke(message);
        }
    }
}
