using System;
using System.Collections;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Only for the game's own bounded foreach loops with a finally/Dispose.
    // Never return this object to an external caller of GetEnumerator.
    internal sealed class ResidentCursor<T> : IEnumerator<T> where T : class
    {
        [ThreadStatic] static ResidentCursor<T> spare;
        HashSet<T>.Enumerator inner;

        internal static ResidentCursor<T> Open(HashSet<T> values)
        {
            var result=spare ?? new ResidentCursor<T>();
            spare=null;
            result.inner=values.GetEnumerator();
            return result;
        }

        public T Current { get { return inner.Current; } }
        object IEnumerator.Current { get { return inner.Current; } }
        public bool MoveNext() { return inner.MoveNext(); }
        public void Reset() { throw new NotSupportedException(); }

        public void Dispose()
        {
            inner.Dispose();
            inner=default;
            spare=this;
        }
    }
}
