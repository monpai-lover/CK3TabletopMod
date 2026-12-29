using System;
using System.Reflection;

namespace CK3TabletopMod
{
    internal static class ResidentWarmTables
    {
        // The open definitions cannot be prepared by Mono. Resolve only the
        // table methods and their own compiler-generated work delegates, for
        // the actual DTO types. No rows, runtime instances or callbacks run.
        internal static int Prepare(Type owner,Type[] records,Func<MethodBase,bool> request)
        {
            const BindingFlags visibility=BindingFlags.Public|BindingFlags.NonPublic;
            const BindingFlags methods=visibility|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly;
            int count=0;
            foreach(var method in owner.GetMethods(methods))
            {
                if(!method.IsGenericMethodDefinition || method.GetGenericArguments().Length!=1 ||
                    (method.Name!="Capture" && method.Name!="Prepare" && method.Name!="Complete")) continue;
                foreach(var type in records)
                    if(request(method.MakeGenericMethod(type)))count++;
            }
            foreach(var scope in owner.GetNestedTypes(visibility))
            {
                if(!scope.IsGenericTypeDefinition || scope.GetGenericArguments().Length!=1 ||
                    !scope.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),false))continue;
                foreach(var type in records)
                    foreach(var method in scope.MakeGenericType(type).GetMethods(methods))
                        if(!method.ContainsGenericParameters &&
                            method.Name.StartsWith("<Prepare>",StringComparison.Ordinal) && request(method))count++;
            }
            return count;
        }
    }
}
