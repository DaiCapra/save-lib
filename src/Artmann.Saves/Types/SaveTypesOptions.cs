using System;
using System.Collections.Generic;
using System.Reflection;

namespace Artmann.Saves
{
    // What a game tells SaveTypes. Read once, when SaveTypes is built; later changes here don't reach it.
    public sealed class SaveTypesOptions
    {
        // The game's own assemblies: their data types may appear in a save.
        public List<Assembly> TrustedAssemblies { get; } = new List<Assembly>();

        // Trusted by simple assembly name, for assemblies the configuring code can't reference.
        public List<string> TrustedAssemblyNames { get; } = new List<string>();

        // Types written by their simple name, or their full name when the simple name collides. Their assemblies are
        // trusted too, and a name without an assembly is looked up in them first.
        public List<ShortNameSource> ShortNames { get; } = new List<ShortNameSource>();

        // Base types and interfaces whose implementations are machinery, never data (services, controllers). Delegates
        // and anything deriving from UnityEngine.Object are never data without being listed.
        public List<Type> NeverData { get; } = new List<Type>();

        // Generic type definitions allowed on top of the built-in collections, e.g. typeof(LinkedList<>).
        public List<Type> AllowedGenerics { get; } = new List<Type>();

        // Text replaced in every type name read, in order: lets saves from before a namespace or assembly rename load.
        public List<TypeNameRename> Renames { get; } = new List<TypeNameRename>();
    }

    public sealed class ShortNameSource
    {
        // Types of the assembly whose namespace starts with the prefix get short names.
        public ShortNameSource(Assembly assembly, string namespacePrefix)
        {
            Assembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
            NamespacePrefix = namespacePrefix ?? throw new ArgumentNullException(nameof(namespacePrefix));
        }

        public Assembly Assembly { get; }

        public string NamespacePrefix { get; }
    }

    public sealed class TypeNameRename
    {
        public TypeNameRename(string oldText, string newText)
        {
            if (string.IsNullOrEmpty(oldText))
            {
                throw new ArgumentException("A rename needs the old text.", nameof(oldText));
            }

            OldText = oldText;
            NewText = newText ?? throw new ArgumentNullException(nameof(newText));
        }

        public string OldText { get; }

        public string NewText { get; }
    }
}
