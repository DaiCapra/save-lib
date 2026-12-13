using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Artmann.Saves
{
    // Shrinks polymorphic "$type" headers in saves. Newtonsoft's default binder writes
    // the full assembly-qualified name for every component (e.g.
    // "Game.Foundation.STransform, Game") thousands of times. Types from the short-name
    // sources get just their simple name ("STransform"), resolved back on load.
    //
    // Primitives, arrays and generics get a portable name. Anything else (types
    // from other assemblies) falls through to the default binder. Loading old saves still
    // works: their full "Namespace.Type, Assembly" strings carry an assembly name, which
    // we route straight to the default binder.
    //
    // Every type read is checked against SaveTypes.IsAllowed.
    public sealed class SaveTypeBinder : ISerializationBinder
    {
        private readonly DefaultSerializationBinder _default = new DefaultSerializationBinder();

        public SaveTypeBinder(SaveTypes types)
        {
            Types = types ?? throw new ArgumentNullException(nameof(types));
        }

        public SaveTypes Types { get; }

        public void BindToName(Type serializedType, out string assemblyName, out string typeName)
        {
            var token = Types.ToShortToken(serializedType) ?? Types.ToPortableName(serializedType);
            if (token != null)
            {
                assemblyName = null;
                typeName = token;
                return;
            }

            _default.BindToName(serializedType, out assemblyName, out typeName);
        }

        public Type BindToType(string assemblyName, string typeName)
        {
            var name = Types.Rename(typeName);
            var assembly = Types.Rename(assemblyName);

            // Short-name types are trusted data: no need to ask the policy again.
            if (string.IsNullOrEmpty(assembly) && Types.FromShortToken(name) is { } type)
            {
                return type;
            }

            Types.CheckLength(typeName);
            Types.CheckLength(name);
            var portable = string.IsNullOrEmpty(assembly) ? Types.FromPortableName(name) : null;
            var result = portable ?? _default.BindToType(assembly, name);
            if (result != null && !Types.IsAllowed(result))
            {
                throw new JsonSerializationException($"Type not allowed in a save: {typeName}");
            }

            return result;
        }
    }
}
