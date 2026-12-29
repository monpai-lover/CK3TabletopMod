using System;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Newtonsoft.Json;

namespace CK3TabletopMod
{
    // Current Unity Mono has the public Span-based TryFormat API. The
    // mod also builds against net48, which lacks Span. Bind only to the
    // runtime's own numeric formatter, with JsonConvert as a fallback.
    internal static class ResidentTimes
    {
        internal const int Space=34;
        delegate int Format<T>(T value,char[] buffer,int start,char[] format,IFormatProvider provider);
        static readonly char[] roundTrip={'R'};
        static readonly Format<double> time=Bind<double>(new[]{0d,-2d,1e-22,1023.4567,Math.PI,double.Epsilon},JsonConvert.ToString);
        static readonly Format<float> scalar=Bind<float>(new[]{0f,-2f,1e-22f,1023.4567f,(float)Math.PI,float.Epsilon},JsonConvert.ToString);

        static Format<T> Bind<T>(T[] samples,Func<T,string> reference)
        {
            try
            {
                var runtime=typeof(T).Assembly;
                var dst=runtime.GetType("System.Span`1")?.MakeGenericType(typeof(char));
                var spec=runtime.GetType("System.ReadOnlySpan`1")?.MakeGenericType(typeof(char));
                if(dst==null || spec==null) return null;
                var write=typeof(T).GetMethod("TryFormat", BindingFlags.Public|BindingFlags.Instance,null,
                    new[]{dst,typeof(int).MakeByRefType(),spec,typeof(IFormatProvider)},null);
                var range=dst.GetConstructor(new[]{typeof(char[]),typeof(int),typeof(int)});
                var label=spec.GetConstructor(new[]{typeof(char[])});
                if(write?.ReturnType!=typeof(bool) || range==null || label==null) return null;
                // Equivalent to value.TryFormat(buffer.AsSpan(start,32),
                // out n, format, provider) ? n : 0. No shared scratch buffer.
                var method=new DynamicMethod("Format"+typeof(T).Name,typeof(int),
                    new[]{typeof(T),typeof(char[]),typeof(int),typeof(char[]),typeof(IFormatProvider)});
                var il=method.GetILGenerator();
                var written=il.DeclareLocal(typeof(int));
                var success=il.DefineLabel();
                il.Emit(OpCodes.Ldarga_S,(byte)0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldc_I4_S,(sbyte)32);
                il.Emit(OpCodes.Newobj,range);
                il.Emit(OpCodes.Ldloca_S,written);
                il.Emit(OpCodes.Ldarg_3);
                il.Emit(OpCodes.Newobj,label);
                il.Emit(OpCodes.Ldarg_S,(byte)4);
                il.Emit(OpCodes.Call,write);
                il.Emit(OpCodes.Brtrue_S,success);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                il.MarkLabel(success);
                il.Emit(OpCodes.Ldloc,written);
                il.Emit(OpCodes.Ret);
                var result=(Format<T>)method.CreateDelegate(typeof(Format<T>));
                var chars=new char[Space];
                foreach(var value in samples)
                {
                    int length=Finish(chars,0,result(value,chars,0,roundTrip,CultureInfo.InvariantCulture));
                    if(length==0 || new string(chars,0,length)!=reference(value)) return null;
                }
                return result;
            }
            catch(Exception) { return null; }
        }

        // Match JsonConvert.EnsureDecimalPlace for a finite round-trip
        // token. The exponent, decimal point and sign are culture invariant.
        static int Finish(char[] text,int start,int count)
        {
            if(count<=0 || count>32)return 0;
            for(int j=start;j<start+count;j++)
                if(text[j]=='.' || text[j]=='E' || text[j]=='e')return count;
            text[start+count]='.';
            text[start+count+1]='0';
            return count+2;
        }

        internal static int Timestamp(double value,char[] buffer,int start)
        {
            if(time==null || double.IsInfinity(value) || double.IsNaN(value))return 0;
            return Finish(buffer,start,time(value,buffer,start,roundTrip,CultureInfo.InvariantCulture));
        }

        internal static int Scalar(float value,char[] buffer,int start)
        {
            if(scalar==null || float.IsInfinity(value) || float.IsNaN(value))return 0;
            return Finish(buffer,start,scalar(value,buffer,start,roundTrip,CultureInfo.InvariantCulture));
        }
    }
}
