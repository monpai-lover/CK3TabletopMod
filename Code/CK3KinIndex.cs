using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // No array sized to the highest unit ID. A dense block costs one Int32
    // per ID. Sparse blocks (including very large imported IDs) start small.
    internal sealed class KinIndex
    {
        const int Bits=9,Size=1<<Bits;
        // One private spare per growth step. The address table is only
        // used on the owning thread and never escapes to a saved page.
        // Recycling the old buffers of a dense block caps spare storage
        // at 616 integers, even for very sparse imported identities.
        readonly int[][] spare=new int[7][];
        int[] Take(int level,int count)
        {
            var buffer=spare[level];
            spare[level]=null;
            if(buffer==null)return new int[count];
            Array.Clear(buffer,0,buffer.Length);
            return buffer;
        }

        // A handful of entries needs no rank table. Medium blocks keep a
        // presence bit per ID, four offsets for 128-ID groups, then addresses
        // ordered by ID. Dense blocks have the original direct read path.
        sealed class Block
        {
            const int MaskWords=Size/32,Header=MaskWords+Size/128,Pairs=16;
            internal int[] Slots;
            internal int Used;
            int level;
            internal Block(KinIndex owner){Slots=owner.Take(0,8);}

            void Grow(KinIndex owner,int count)
            {
                var expanded=owner.Take(level+1,count);
                Array.Copy(Slots,expanded,Slots.Length);
                owner.spare[level++]=Slots;
                Slots=expanded;
            }

            static int Pop(uint x)
            {
                x-=(x>>1)&0x55555555u;
                x=(x&0x33333333u)+((x>>2)&0x33333333u);
                return (int)(unchecked(((x+(x>>4))&0x0f0f0f0fu)*0x01010101u)>>24);
            }
            static int Offset(int[] data,int word,int bit)
            {
                int at=Header+data[MaskWords+(word>>2)];
                for(int i=word&~3;i<word;i++)at+=Pop((uint)data[i]);
                return at+Pop((uint)(data[word]&unchecked(bit-1)));
            }
            internal int Get(int key)
            {
                var data=Slots;
                if(data.Length==Size)return data[key];
                if(data.Length<=2*Pairs)
                {
                    for(int i=0;i<Used*2;i+=2)if(data[i]==key)return data[i+1];
                    return 0;
                }
                int word=key>>5,bit=1<<(key&31);
                return (data[word]&bit)==0 ? 0 : data[Offset(data,word,bit)];
            }
            internal void Put(int key,int location,KinIndex owner)
            {
                var data=Slots;
                if(data.Length==Size){data[key]=location;return;}
                if(data.Length<=2*Pairs)
                {
                    for(int i=0;i<Used*2;i+=2)if(data[i]==key){data[i+1]=location;return;}
                    if(Used<Pairs)
                    {
                        if(Used*2==data.Length)Grow(owner,2*data.Length);
                        Slots[2*Used]=key;
                        Slots[2*Used+1]=location;
                        Used++;
                        return;
                    }
                    // Build ranks once. Restoring a sparse block must not
                    // depend on the order in which death events were saved.
                    Slots=owner.Take(level+1,Header+Pairs*2);
                    for(int i=0;i<data.Length;i+=2)Slots[data[i]>>5]|=1<<(data[i]&31);
                    int rank=0;
                    for(int word=0;word<MaskWords;word++)
                    {
                        if((word&3)==0)Slots[MaskWords+(word>>2)]=rank;
                        rank+=Pop((uint)Slots[word]);
                    }
                    for(int i=0;i<data.Length;i+=2)
                        Slots[Offset(Slots,data[i]>>5,1<<(data[i]&31))]=data[i+1];
                    owner.spare[level++]=data;
                }
                Insert(key,location,owner);
            }
            void Insert(int key,int location,KinIndex owner)
            {
                int word=key>>5,bit=1<<(key&31);
                int at=Offset(Slots,word,bit);
                if((Slots[word]&bit)!=0){Slots[at]=location;return;}
                if(Used==Size/2)
                {
                    var dense=new int[Size];
                    int from=Header;
                    for(int k=0;k<Size;k++)
                        if((Slots[k>>5]&(1<<(k&31)))!=0)dense[k]=Slots[from++];
                    dense[key]=location;
                    owner.spare[level]=Slots;
                    Slots=dense;
                    return;
                }
                if(Header+Used==Slots.Length)Grow(owner,Header+Used*2);
                if(at<Header+Used)Array.Copy(Slots,at,Slots,at+1,Header+Used-at);
                Slots[at]=location;
                Slots[word]|=bit;
                for(int group=MaskWords+(word>>2)+1;group<Header;group++)Slots[group]++;
                Used++;
            }
        }
        readonly Dictionary<long,Block> blocks=new Dictionary<long,Block>();
        long last=-1;
        Block recent;
        internal int Get(long id)
        {
            if(id<0)return 0;
            long n=id>>Bits;
            if(n==last)return recent.Get((int)id&(Size-1));
            if(!blocks.TryGetValue(n,out var block))return 0;
            last=n;recent=block;
            return block.Get((int)id&(Size-1));
        }
        internal void Put(long id,int location)
        {
            long n=id>>Bits;
            if(n!=last)
            {
                if(!blocks.TryGetValue(n,out recent))blocks[n]=recent=new Block(this);
                last=n;
            }
            recent.Put((int)id&(Size-1),location,this);
        }
    }
}
