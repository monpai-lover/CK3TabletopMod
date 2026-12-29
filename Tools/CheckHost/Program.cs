#if CK3_HOST_TESTS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace CK3TabletopMod.CheckHost
{
    // Mirror Main.ApplyHarmonyPatches' class discovery without loading Unity,
    // executing mod code, or installing the patches into the current process.
    internal static class Program
    {
        private const BindingFlags Declared = BindingFlags.Static | BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private sealed class Resolver : MetadataAssemblyResolver
        {
            private readonly PathAssemblyResolver paths;
            private readonly string game;

            public Resolver(string nml, string managed)
            {
                game = Path.Combine(nml, "AssemblyPublicizer", "publicized_assemblies", "Assembly-CSharp_publicized.dll");
                if (!File.Exists(game)) throw new FileNotFoundException("Missing NeoModLoader publicized assembly", game);
                string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
                var files = Directory.GetFiles(runtime, "*.dll")
                    .Concat(Directory.GetFiles(nml, "*.dll"))
                    .Concat(Directory.GetFiles(managed, "*.dll"));
                paths = new PathAssemblyResolver(files);
            }

            public override Assembly Resolve(MetadataLoadContext context, AssemblyName name)
            {
                return name.Name == "Assembly-CSharp" ? context.LoadFromAssemblyPath(game) : paths.Resolve(context, name);
            }
        }

        private static Type ValueType(Type type) => type.IsByRef ? type.GetElementType() : type;

        private static MethodInfo ResolveTarget(CustomAttributeData patch)
        {
            var args = patch.ConstructorArguments;
            Type owner = (Type)args[0].Value;
            string method = (string)args[1].Value;
            MethodInfo target;
            if (args.Count == 2) target = owner.GetMethod(method, Declared);
            else
            {
                var overload = (IEnumerable<CustomAttributeTypedArgument>)args[2].Value;
                target = owner.GetMethod(method, Declared, null, overload.Select(x => (Type)x.Value).ToArray(), null);
            }
            if (target == null) throw new MissingMethodException(owner.FullName, method);
            return target;
        }

        private static void VerifyHook(MethodInfo hook, MethodInfo target, ref Type state)
        {
            if (!hook.IsStatic) throw new InvalidOperationException(hook + " must be static");
            var arguments = target.GetParameters();
            foreach (var parameter in hook.GetParameters())
            {
                string key = parameter.Name;
                Type actual = ValueType(parameter.ParameterType), expected;
                if (key == "__instance") expected = target.IsStatic ? null : target.DeclaringType;
                else if (key == "__result") expected = target.ReturnType;
                else if (key == "__state")
                {
                    if (state == null && hook.Name == "Prefix" && parameter.ParameterType.IsByRef) state = actual;
                    expected = state;
                }
                else
                {
                    ParameterInfo argument = key.StartsWith("__", StringComparison.Ordinal) &&
                        int.TryParse(key.Substring(2), out int i) ? arguments.ElementAtOrDefault(i) :
                        arguments.SingleOrDefault(a => a.Name == key);
                    expected = argument == null ? null : ValueType(argument.ParameterType);
                }
                if (expected == null || expected.FullName == "System.Void" ||
                    (actual != expected && (parameter.ParameterType.IsByRef || !actual.IsAssignableFrom(expected))))
                    throw new InvalidOperationException($"{target} — {hook.Name} parameter {parameter} cannot bind to {expected}");
            }
        }

        private static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 3)
            {
                Console.Error.WriteLine("Usage: CheckHost <NeoModLoader folder> [Managed folder] [compiled mod DLL]");
                return 2;
            }
            string nml = Path.GetFullPath(args[0]);
            string managed = args.Length >= 2 ? Path.GetFullPath(args[1]) : Path.Combine(nml, "Managed");
            string file = Path.GetFullPath(args.Length == 3 ? args[2] : "bin/Release/net48/CK3TabletopMod.dll");
            using (var context = new MetadataLoadContext(new Resolver(nml, managed)))
            {
                var mod = context.LoadFromAssemblyPath(file);
                int classes = 0, hooks = 0, parameters = 0, failures = 0;
                var required = new HashSet<string>
                {
                    "CityManager.newCity", "City.generateName", "City.setCulture", "KingdomWindow.showStatsRows",
                    "LanguageWindow.showTopPartInformation", "CultureWindow.showTopPartInformation",
                    "ReligionWindow.showTopPartInformation", "ActorManager.loadFromSave", "ActorManager.update",
                    "Actor.getMovementDelta", "ProjectileManager.spawn", "MapBox.applyAttack", "SelectedUnit.select"
                };
                foreach (Type type in mod.GetTypes())
                {
                    foreach (var patch in type.GetCustomAttributesData().Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch"))
                    {
                        try
                        {
                            MethodInfo target = ResolveTarget(patch);
                            var callbacks = type.GetMethods(Declared)
                                .Where(m => m.Name == "Prefix" || m.Name == "Postfix" || m.Name == "Finalizer")
                                .OrderBy(m => m.Name == "Prefix" ? 0 : 1).ToArray();
                            if (callbacks.Length == 0) throw new InvalidOperationException("Patch has no supported hook");
                            Type state = null;
                            foreach (MethodInfo hook in callbacks)
                            {
                                VerifyHook(hook, target, ref state);
                                hooks++;
                                parameters += hook.GetParameters().Length;
                            }
                            required.Remove(target.DeclaringType.Name + "." + target.Name);
                            classes++;
                        }
                        catch (Exception ex)
                        {
                            failures++;
                            Console.Error.WriteLine(type.FullName + ": " + ex.Message);
                        }
                    }
                }
                if (required.Count != 0) Console.Error.WriteLine("Missing required patches: " + string.Join(", ", required));
                Console.WriteLine($"Resolved {classes} Harmony targets, {hooks} callbacks, {parameters} parameters");
                return failures == 0 && required.Count == 0 ? 0 : 1;
            }
        }
    }
}
#endif
