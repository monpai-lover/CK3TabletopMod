using System;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // The age law is evaluated on the simulation thread. A species'
        // probability curve is shared by many citizens of the same age.
        // Cache the exact double, never the person-specific roll.
        struct Chance
        {
            internal int Age;
            internal float Life;
            internal double Cutoff;
        }

        static readonly Chance[] risks=new Chance[512];

        static bool OldAge(long id,int month,int age,float life)
        {
            if(!(life>0 && age>life)) return false;
            ref var hit=ref risks[(age ^ ((int)life*31)) & 511];
            if(hit.Age!=age || hit.Life!=life)
            {
                hit.Age=age;
                hit.Life=life;
                hit.Cutoff=Math.Min(9000,10000 / (1 + Math.Exp(-5.0 * ((age - life) / life - .5))));
            }
            return Mix(unchecked(id + 991L * month)) % 10000 < hit.Cutoff;
        }
    }
}
