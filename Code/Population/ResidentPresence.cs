using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MonoMod.Cil;
using Mono.Cecil;
using Mono.Cecil.Cil;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CK3TabletopMod
{
    // Json.NET allocates one dictionary containing every property on every
    // ActorData object, including all the missing properties in the save.
    // Pool the dictionary and omit only proven redundant initial entries.
    // Json.NET still sees all input keys and processes nulls, aliases and
    // required values. An unfamiliar schema reuses only the storage.
    [HarmonyPatch]
    internal static class ResidentPresence
    {
        static MethodBase TargetMethod()
        {
            var type=typeof(JsonTextReader).Assembly.GetType(
                "Newtonsoft.Json.Serialization.JsonSerializerInternalReader");
            if(type==null) return null;
            foreach(var method in AccessTools.GetDeclaredMethods(type))
            {
                if(method.Name!="PopulateObject" || method.IsStatic || method.ReturnType!=typeof(object))
                    continue;
                var p=method.GetParameters();
                if(p.Length>=3 && p[0].ParameterType==typeof(object) &&
                    p[1].ParameterType==typeof(JsonReader) && p[2].ParameterType==typeof(JsonObjectContract))
                    return method;
            }
            return null;
        }

        static bool Prepare() { return TargetMethod()!=null; }

        static ResidentKeys Owner(object target,JsonReader reader)
        {
            return target is ActorData && reader is JsonTextReader text ?
                text.PropertyNameTable as ResidentKeys : null;
        }

        static void PrepareDefaults(ResidentKeys owner,JsonPropertyCollection keys)
        {
            owner.CheckedDefaults=true;
            try
            {
                foreach(var m in Harmony.GetAllPatchedMethods())
                {
                    var type=m.DeclaringType;
                    if(type==typeof(ActorData) || type==typeof(BaseObjectData) ||
                        type==typeof(BaseSystemData) || type==typeof(ReflectionValueProvider)) return;
                }
                owner.Required=ResidentDefaults.Plan(JsonHelper.reader,keys);
                owner.Source=keys;
            }
            catch(Exception) { owner.Required=null; }
        }

        // A nested object cannot borrow a dictionary still in use. On a
        // thrown read there is nothing to return. No storage outlives the
        // private name table attached to this particular map reader.
        static Dictionary<JsonProperty,T> Begin<T>(IEnumerable<JsonProperty> source,
            Func<JsonProperty,JsonProperty> key,Func<JsonProperty,T> value,object target,JsonReader reader)
        {
            var owner=Owner(target,reader);
            if (owner==null || !(owner.Free is Dictionary<JsonProperty,T> saved) ||
                !(source is JsonPropertyCollection keys) || keys.GetType()!=typeof(JsonPropertyCollection))
                return source.ToDictionary(key,value);
            owner.Free=null;
            ResidentKeys.Reused++;
            if(!owner.CheckedDefaults)PrepareDefaults(owner,keys);
            var plan=owner.Required;
            if(plan!=null && ReferenceEquals(owner.Source,keys) && keys.Count==68 &&
                ResidentDefaults.Fresh((ActorData)target))
            {
                // SetPropertyPresence records any explicit key by indexer,
                // including keys that are absent from this initial list.
                for(int i=0;i<plan.Length;i++)saved.Add(key(plan[i]),value(plan[i]));
                ResidentKeys.Omitted+=keys.Count-plan.Length;
                return saved;
            }
            for(int i=0; i<keys.Count; i++)
            {
                var property=keys[i];
                saved.Add(key(property),value(property));
            }
            return saved;
        }

        static void Finish<T>(object target,JsonReader reader,Dictionary<JsonProperty,T> used)
        {
            if(used==null || used.Count>256) return;
            var owner=Owner(target,reader);
            if(owner==null || owner.Free!=null) return;
            used.Clear();
            owner.Free=used;
            owner.Labels.Share((ActorData)target);
        }

        // Match the exact presence table constructor and local. Edit these
        // two call sites in place, keeping all branches, nested catches and
        // finally regions in the original body. Other library versions or
        // mods with a different layout retain the ordinary implementation.
        [HarmonyILManipulator]
        static void Reuse(ILContext il)
        {
            var method=TargetMethod();
            var locals=method?.GetMethodBody()?.LocalVariables;
            if (locals==null || locals.Count==0) return;
            var type=locals[0].LocalType;
            if (!type.IsGenericType || type.GetGenericTypeDefinition()!=typeof(Dictionary<,>)) return;
            var args=type.GetGenericArguments();
            var entry=args[1];
            if (args[0]!=typeof(JsonProperty) || !entry.IsEnum ||
                entry.Name!="PropertyPresence" || entry.DeclaringType!=method.DeclaringType) return;
            Instruction rent=null,done=null;
            foreach(var op in il.Instrs)
            {
                if(op.OpCode!=OpCodes.Call || !(op.Operand is MethodReference call)) continue;
                if(call.Name=="OnDeserialized" && call.DeclaringType.FullName==method.DeclaringType.FullName)
                {
                    if(done!=null || op.Next?.OpCode!=OpCodes.Ldarg_1) return;
                    done=op;
                }
                if(call.Name!="ToDictionary" || call.DeclaringType.FullName!=typeof(Enumerable).FullName) continue;
                if(rent!=null || !(call is GenericInstanceMethod factory) || call.Parameters.Count!=3 ||
                    factory.GenericArguments.Count!=3 || factory.GenericArguments[0].FullName!=typeof(JsonProperty).FullName ||
                    factory.GenericArguments[1].FullName!=typeof(JsonProperty).FullName ||
                    factory.GenericArguments[2].FullName!=entry.FullName.Replace('+','/') ||
                    op.Next?.OpCode!=OpCodes.Stloc_0) return;
                rent=op;
            }
            if (rent==null || done==null || il.Instrs.IndexOf(done)<=il.Instrs.IndexOf(rent)) return;
            var start=AccessTools.Method(typeof(ResidentPresence),nameof(Begin)).MakeGenericMethod(entry);
            var close=AccessTools.Method(typeof(ResidentPresence),nameof(Finish)).MakeGenericMethod(entry);
            var cursor=new ILCursor(il);
            cursor.Goto(done,MoveType.After);
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldarg_2);
            cursor.Emit(OpCodes.Ldloc_0);
            cursor.Emit(OpCodes.Call,close);
            // A cached delegate path branches directly to the old call.
            // Leave that instruction in place as the first extra argument.
            rent.OpCode=OpCodes.Ldarg_1;
            rent.Operand=null;
            cursor.Goto(rent,MoveType.After);
            cursor.Emit(OpCodes.Ldarg_2);
            cursor.Emit(OpCodes.Call,start);
        }
    }
}
