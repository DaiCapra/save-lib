using System.IO;

namespace Artmann.Saves
{
    public static class SlotNames
    {
        // A name safe to use as one folder: invalid file name characters become '-'. Null or empty gives "unknown".
        public static string Sanitize(string name)
        {
            if (name == null)
            {
                return "unknown";
            }

            foreach (var c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '-');
            }

            // "." and ".." pass the invalid-char filter but resolve as directory navigation: the save would escape
            // its slot folder and vanish from the list. Windows also strips trailing dots and spaces from folder
            // names, which would desync the folder from the listed name.
            name = name.TrimEnd('.', ' ');
            if (string.IsNullOrEmpty(name))
            {
                name = "unknown";
            }

            return name;
        }
    }
}
