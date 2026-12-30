#nullable enable
using System;
using System.Linq;
using System.Reflection;

namespace RiMCP.Util
{
    // Harmony as RimWorld's mod loader supplies it, bound by reflection: the core bridge and the
    // stand-alone compatibility checks run without it.
    internal sealed class HarmonyBinding
    {
        private const int PatchParameters = 5;
        private const int OriginalAt = 0;
        private const int PrefixAt = 1;
        private const int PostfixAt = 2;
        private readonly object owner;
        private readonly MethodInfo patch;
        private readonly Type wrapper;

        private HarmonyBinding(object owner, MethodInfo patch, Type wrapper)
        {
            this.owner = owner;
            this.patch = patch;
            this.wrapper = wrapper;
        }

        // Null when no Harmony is loaded.
        public static HarmonyBinding? For(string id)
        {
            Type? harmony = Loaded("Harmony");
            Type? wrapper = Loaded("HarmonyMethod");
            if (harmony == null || wrapper == null)
            {
                return null;
            }
            MethodInfo patch = harmony.GetMethods().Single(method => method.Name == "Patch" &&
                method.GetParameters().Length >= PatchParameters && method.GetParameters()[PrefixAt].ParameterType == wrapper);
            return new HarmonyBinding(Activator.CreateInstance(harmony, id), patch, wrapper);
        }

        public static bool Available
        {
            get { return Loaded("Harmony") != null; }
        }

        public void Patch(MethodInfo original, MethodInfo prefix, MethodInfo? postfix = null)
        {
            object?[] arguments = new object?[patch.GetParameters().Length];
            arguments[OriginalAt] = original;
            arguments[PrefixAt] = Wrap(prefix);
            arguments[PostfixAt] = Wrap(postfix);
            Reflect.Call(patch, owner, arguments);
        }

        private object? Wrap(MethodInfo? method)
        {
            return method == null ? null : Activator.CreateInstance(wrapper, method);
        }

        private static Type? Loaded(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("HarmonyLib." + name))
                .FirstOrDefault(type => type != null);
        }
    }
}
