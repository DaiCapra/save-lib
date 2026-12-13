using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Artmann.Saves
{
    // The files of one slot, by name. A file is bytes or text. Text is stored as UTF-8 with no byte order mark.
    // Once handed to a store, a file's content must not change: it may be written on another thread.
    public sealed class SlotFiles
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly Dictionary<string, object> _files = new Dictionary<string, object>(StringComparer.Ordinal);

        public int Count => _files.Count;

        public IEnumerable<string> Names => _files.Keys;

        public SlotFiles Add(string name, byte[] bytes)
        {
            _files[name] = bytes ?? throw new ArgumentNullException(nameof(bytes));
            return this;
        }

        public SlotFiles Add(string name, string text)
        {
            _files[name] = text ?? throw new ArgumentNullException(nameof(text));
            return this;
        }

        public bool Contains(string name)
        {
            return _files.ContainsKey(name);
        }

        // True when the file was added as text.
        public bool IsText(string name)
        {
            return _files.TryGetValue(name, out var content) && content is string;
        }

        // The file as bytes, text encoded as UTF-8. Null when there is no such file.
        public byte[] Bytes(string name)
        {
            if (!_files.TryGetValue(name, out var content))
            {
                return null;
            }

            return content is string text ? Utf8.GetBytes(text) : (byte[])content;
        }

        // The file as text, bytes read as UTF-8 (a byte order mark is skipped). Null when there is no such file.
        public string Text(string name)
        {
            if (!_files.TryGetValue(name, out var content))
            {
                return null;
            }

            if (content is string text)
            {
                return text;
            }

            using (var reader = new StreamReader(new MemoryStream((byte[])content), Utf8, detectEncodingFromByteOrderMarks: true))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
