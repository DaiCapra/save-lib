using System;
using System.Collections.Generic;
using System.Text;

namespace Artmann.Saves
{
    // Type names without an assembly, so .NET, Mono and IL2CPP write and read the same ones
    // (each keeps bool and List in an assembly of its own). Covers what SaveTypes allows:
    // plain types, arrays, the allowed generics and the short-name assemblies' own generics.
    //
    //   System.Boolean
    //   STransform[]
    //   Game.Htn.Conditions.Condition`2<Key;System.Boolean>
    //
    // Arguments are split by ';' because Newtonsoft cuts type names at commas.
    // These names say nothing about safety: callers still ask SaveTypes.IsAllowed.
    internal static class PortableTypeNames
    {
        private const int MaxDepth = 16;

        private const string ArraySuffix = "[]";

        // Null when the type has no portable name.
        public static string ToName(SaveTypes types, Type type)
        {
            var name = new StringBuilder();
            return TryAppend(types, name, type) ? name.ToString() : null;
        }

        // Null when the name is not a portable one or is broken.
        public static Type ToType(SaveTypes types, string name)
        {
            return name.Length > SaveTypes.MaxNameLength ? null : Parse(types, name, 0);
        }

        private static bool TryAppend(SaveTypes types, StringBuilder name, Type type)
        {
            if (type.IsArray)
            {
                return TryAppendArray(types, name, type);
            }

            if (type.IsGenericType)
            {
                return TryAppendGeneric(types, name, type);
            }

            var token = types.ToShortToken(type);
            if (token == null && IsPlain(type))
            {
                token = type.FullName;
            }

            name.Append(token);
            return token != null;
        }

        private static bool TryAppendArray(SaveTypes types, StringBuilder name, Type type)
        {
            var isSupported = type.GetArrayRank() == 1 && TryAppend(types, name, type.GetElementType());
            name.Append(ArraySuffix);
            return isSupported;
        }

        private static bool TryAppendGeneric(SaveTypes types, StringBuilder name, Type type)
        {
            var definition = type.GetGenericTypeDefinition();
            if (types.FindPortableDefinition(definition.FullName) != definition)
            {
                return false;
            }

            name.Append(definition.FullName);
            var separator = '<';
            foreach (var argument in type.GetGenericArguments())
            {
                name.Append(separator);
                if (!TryAppend(types, name, argument))
                {
                    return false;
                }

                separator = ';';
            }

            name.Append('>');
            return true;
        }

        private static Type Parse(SaveTypes types, string name, int depth)
        {
            if (depth > MaxDepth || name.Length == 0)
            {
                return null;
            }

            if (name.EndsWith(ArraySuffix, StringComparison.Ordinal))
            {
                return Parse(types, name.Substring(0, name.Length - ArraySuffix.Length), depth + 1)?.MakeArrayType();
            }

            var open = name.IndexOf('<');
            if (open < 0)
            {
                return types.FromShortToken(name) ?? FindPlain(name);
            }

            return name[name.Length - 1] == '>' ? ParseGeneric(types, name, open, depth) : null;
        }

        private static Type ParseGeneric(SaveTypes types, string name, int open, int depth)
        {
            var definition = open > 0 ? types.FindPortableDefinition(name.Substring(0, open)) : null;
            if (definition == null)
            {
                return null;
            }

            var arguments = new List<Type>();
            var start = open + 1;
            var nesting = 0;
            for (var i = start; i < name.Length; i++)
            {
                var isLast = i == name.Length - 1;
                var isEnd = isLast || (name[i] == ';' && nesting == 0);
                if (isEnd)
                {
                    var argument = Parse(types, name.Substring(start, i - start), depth + 1);
                    if (argument == null)
                    {
                        return null;
                    }

                    arguments.Add(argument);
                    start = i + 1;
                }
                else if (name[i] == '<')
                {
                    nesting++;
                }
                else if (name[i] == '>')
                {
                    nesting--;
                }
            }

            return Make(definition, arguments);
        }

        private static Type Make(Type definition, List<Type> arguments)
        {
            if (arguments.Count != definition.GetGenericArguments().Length)
            {
                return null;
            }

            try
            {
                return definition.MakeGenericType(arguments.ToArray());
            }
            catch (ArgumentException)
            {
                // An argument breaks the definition's constraints.
                return null;
            }
        }

        private static bool IsPlain(Type type)
        {
            return FindPlain(type.FullName) == type;
        }

        private static Type FindPlain(string fullName)
        {
            switch (fullName)
            {
                case "System.Boolean": return typeof(bool);
                case "System.Byte": return typeof(byte);
                case "System.SByte": return typeof(sbyte);
                case "System.Int16": return typeof(short);
                case "System.UInt16": return typeof(ushort);
                case "System.Int32": return typeof(int);
                case "System.UInt32": return typeof(uint);
                case "System.Int64": return typeof(long);
                case "System.UInt64": return typeof(ulong);
                case "System.Single": return typeof(float);
                case "System.Double": return typeof(double);
                case "System.Char": return typeof(char);
                case "System.String": return typeof(string);
                case "System.Decimal": return typeof(decimal);
                case "System.DateTime": return typeof(DateTime);
                case "System.DateTimeOffset": return typeof(DateTimeOffset);
                case "System.TimeSpan": return typeof(TimeSpan);
                case "System.Guid": return typeof(Guid);
                default: return null;
            }
        }
    }
}
