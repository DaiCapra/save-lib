using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    // Save files are untrusted input. Type names read from "$type" must resolve
    // to the game's data types or to plain data types, never to arbitrary .NET types.
    //
    // Also maps types to the names written for them: short tokens for the configured
    // types, portable names for plain types, arrays and generics (see PortableTypeNames).
    //
    // Built once from SaveTypesOptions and never changed after, so any thread may read it.
    public sealed class SaveTypes
    {
        // Longer names are only ever hostile: Type.GetType overflows the stack on deeply nested ones.
        public const int MaxNameLength = 1024;

        // By name: the library has no reference to UnityEngine.
        private const string UnityObjectName = "UnityEngine.Object";

        private static readonly Dictionary<string, Type> BuiltInGenerics = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            { "System.Collections.Generic.List`1", typeof(List<>) },
            { "System.Collections.Generic.Dictionary`2", typeof(Dictionary<,>) },
            { "System.Collections.Generic.HashSet`1", typeof(HashSet<>) },
            { "System.Collections.Generic.Queue`1", typeof(Queue<>) },
            { "System.Collections.Generic.Stack`1", typeof(Stack<>) },
            { "System.Collections.Generic.KeyValuePair`2", typeof(KeyValuePair<,>) },
            { "System.Nullable`1", typeof(Nullable<>) },
            { "System.ValueTuple`2", typeof(ValueTuple<,>) },
            { "System.ValueTuple`3", typeof(ValueTuple<,,>) },
        };

        private readonly HashSet<Assembly> _trustedAssemblies;
        private readonly HashSet<string> _trustedAssemblyNames;
        private readonly Type[] _neverData;
        private readonly Dictionary<string, Type> _allowedGenerics;
        private readonly TypeNameRename[] _renames;
        private readonly Assembly[] _homeAssemblies;
        private readonly Dictionary<Type, string> _toShortToken = new Dictionary<Type, string>();
        private readonly Dictionary<string, Type> _fromShortToken = new Dictionary<string, Type>(StringComparer.Ordinal);

        public SaveTypes(SaveTypesOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var sources = options.ShortNames.ToArray();
            if (sources.Contains(null))
            {
                throw new ArgumentException("A short name source is null.", nameof(options));
            }

            _homeAssemblies = sources.Select(s => s.Assembly).Distinct().ToArray();
            _trustedAssemblies = new HashSet<Assembly>(NotNull(options.TrustedAssemblies, "trusted assembly").Concat(_homeAssemblies));
            _trustedAssemblyNames = new HashSet<string>(NotNull(options.TrustedAssemblyNames, "trusted assembly name"), StringComparer.Ordinal);
            _neverData = NotNull(options.NeverData, "never-data type").ToArray();
            _renames = NotNull(options.Renames, "rename").ToArray();
            _allowedGenerics = BuildAllowedGenerics(NotNull(options.AllowedGenerics, "allowed generic"));
            BuildShortTokens(sources);
        }

        public bool IsAllowed(Type type)
        {
            if (type == null)
            {
                return false;
            }

            // Enums from any assembly are plain values (e.g. UnityEngine.FullScreenMode in options).
            if (type.IsPrimitive || type.IsEnum || IsPlainValueType(type))
            {
                return true;
            }

            if (type.IsArray)
            {
                return IsAllowed(type.GetElementType());
            }

            if (IsTrusted(type.Assembly))
            {
                return IsData(type) && AreGenericArgumentsAllowed(type);
            }

            if (!IsAllowedGenericDefinition(type))
            {
                return false;
            }

            return AreGenericArgumentsAllowed(type);
        }

        // Saves hold data, never the game's machinery: no services, no Unity objects,
        // no delegates. Reading a type name must not be a way to construct one of those.
        public bool IsData(Type type)
        {
            if (typeof(Delegate).IsAssignableFrom(type))
            {
                return false;
            }

            foreach (var machinery in _neverData)
            {
                if (machinery.IsAssignableFrom(type))
                {
                    return false;
                }
            }

            for (var parent = type.BaseType; parent != null; parent = parent.BaseType)
            {
                if (parent.FullName == UnityObjectName)
                {
                    return false;
                }
            }

            return true;
        }

        // The allowed type a name read from a save stands for, or null when no type has that name.
        // Throws JsonSerializationException for a name that is too long or names a type that isn't allowed.
        public Type Resolve(string typeName)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                return null;
            }

            CheckLength(typeName);
            var name = Rename(typeName);
            CheckLength(name);
            var type = FromShortToken(name)
                ?? FromPortableName(name)
                ?? FindByFullName(name);
            if (type == null)
            {
                return null;
            }

            if (!IsAllowed(type))
            {
                throw new JsonSerializationException($"Type not allowed in a save: {typeName}");
            }

            return type;
        }

        // Before Type.GetType: it overflows the stack on a deeply nested name, which ends the process.
        public void CheckLength(string typeName)
        {
            if (typeName != null && typeName.Length > MaxNameLength)
            {
                throw new JsonSerializationException("Type name too long in a save.");
            }
        }

        // The definition of an allowed generic by its full name, or null.
        public Type FindAllowedGeneric(string fullName)
        {
            return fullName != null && _allowedGenerics.TryGetValue(fullName, out var definition) ? definition : null;
        }

        // The name to write for a type: its short token, else its portable name, else its assembly-qualified name.
        public string ToToken(Type type)
        {
            return ToShortToken(type) ?? ToPortableName(type) ?? type.AssemblyQualifiedName;
        }

        // Null for a type without a short token.
        public string ToShortToken(Type type)
        {
            return _toShortToken.TryGetValue(type, out var token) ? token : null;
        }

        // Null for a token that isn't a short one.
        public Type FromShortToken(string token)
        {
            return token != null && _fromShortToken.TryGetValue(token, out var type) ? type : null;
        }

        // Null when the type has no portable name. Says nothing about safety: ask IsAllowed.
        public string ToPortableName(Type type)
        {
            return PortableTypeNames.ToName(this, type);
        }

        // Null when the name is not a portable one or is broken. Says nothing about safety: ask IsAllowed.
        public Type FromPortableName(string name)
        {
            return name == null ? null : PortableTypeNames.ToType(this, name);
        }

        // The name with the configured renames applied, for names read from older saves.
        public string Rename(string name)
        {
            if (name == null)
            {
                return null;
            }

            foreach (var rename in _renames)
            {
                name = name.Replace(rename.OldText, rename.NewText, StringComparison.Ordinal);
            }

            return name;
        }

        // A generic definition a portable name may use: an allowed one, or one from a short-name assembly.
        internal Type FindPortableDefinition(string fullName)
        {
            var definition = FindAllowedGeneric(fullName);
            for (var i = 0; definition == null && i < _homeAssemblies.Length; i++)
            {
                definition = _homeAssemblies[i].GetType(fullName);
            }

            return definition != null && definition.IsGenericTypeDefinition ? definition : null;
        }

        private bool IsTrusted(Assembly assembly)
        {
            return _trustedAssemblies.Contains(assembly) ||
                   (_trustedAssemblyNames.Count > 0 && _trustedAssemblyNames.Contains(assembly.GetName().Name));
        }

        private bool IsAllowedGenericDefinition(Type type)
        {
            if (!type.IsGenericType)
            {
                return false;
            }

            var definition = type.GetGenericTypeDefinition();
            return FindAllowedGeneric(definition.FullName) == definition;
        }

        private bool AreGenericArgumentsAllowed(Type type)
        {
            if (!type.IsGenericType)
            {
                return true;
            }

            foreach (var argument in type.GetGenericArguments())
            {
                if (!IsAllowed(argument))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsPlainValueType(Type type)
        {
            return type == typeof(string) ||
                   type == typeof(decimal) ||
                   type == typeof(DateTime) ||
                   type == typeof(DateTimeOffset) ||
                   type == typeof(TimeSpan) ||
                   type == typeof(Guid);
        }

        // A broken name is a missing type, not an error of its own kind.
        private Type FindByFullName(string typeName)
        {
            try
            {
                return Type.GetType(typeName, null, FindInAssembly, throwOnError: false);
            }
            catch (Exception e) when (e is ArgumentException || e is TypeLoadException || e is IOException || e is BadImageFormatException)
            {
                return null;
            }
        }

        // As Type.GetType does when called from a short-name assembly: a name without an assembly
        // is looked up there, then in the runtime's core library.
        private Type FindInAssembly(Assembly assembly, string name, bool ignoreCase)
        {
            if (assembly != null)
            {
                return assembly.GetType(name, false, ignoreCase);
            }

            foreach (var home in _homeAssemblies)
            {
                var type = home.GetType(name, false, ignoreCase);
                if (type != null)
                {
                    return type;
                }
            }

            return typeof(object).Assembly.GetType(name, false, ignoreCase);
        }

        private void BuildShortTokens(ShortNameSource[] sources)
        {
            var types = sources.SelectMany(LoadTypes).Distinct();
            foreach (var group in types.GroupBy(t => t.Name))
            {
                // Unique simple name -> use it directly. Collisions fall back to the
                // namespace-qualified name (still drops the assembly suffix).
                var collision = group.Count() > 1;
                foreach (var type in group)
                {
                    var token = collision ? type.FullName : type.Name;
                    if (token == null || _fromShortToken.ContainsKey(token))
                    {
                        continue;
                    }

                    _toShortToken[type] = token;
                    _fromShortToken[token] = type;
                }
            }
        }

        private IEnumerable<Type> LoadTypes(ShortNameSource source)
        {
            Type[] all;
            try
            {
                all = source.Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                all = e.Types.Where(t => t != null).ToArray();
            }

            return all.Where(t =>
                t.Namespace != null &&
                t.Namespace.StartsWith(source.NamespacePrefix, StringComparison.Ordinal) &&
                !t.IsGenericTypeDefinition &&
                IsData(t));
        }

        private static Dictionary<string, Type> BuildAllowedGenerics(IEnumerable<Type> extra)
        {
            var allowed = new Dictionary<string, Type>(BuiltInGenerics, StringComparer.Ordinal);
            foreach (var definition in extra)
            {
                if (!definition.IsGenericTypeDefinition)
                {
                    throw new ArgumentException($"Not a generic type definition: {definition}.", nameof(extra));
                }

                if (allowed.TryGetValue(definition.FullName, out var existing) && existing != definition)
                {
                    throw new ArgumentException($"Two allowed generics are named {definition.FullName}.", nameof(extra));
                }

                allowed[definition.FullName] = definition;
            }

            return allowed;
        }

        private static IEnumerable<T> NotNull<T>(IEnumerable<T> items, string what) where T : class
        {
            var list = items.ToList();
            if (list.Contains(null))
            {
                throw new ArgumentException($"A {what} is null.", nameof(SaveTypesOptions));
            }

            return list;
        }
    }
}
