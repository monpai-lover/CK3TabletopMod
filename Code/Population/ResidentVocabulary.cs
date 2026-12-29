using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Deserialization can keep millions of immutable "human" and "bread"
    // labels alive until the map has finished loading. Share only equal,
    // short identifiers. Never pool a bag, trait list or player-supplied
    // personal name. The whole vocabulary dies with its JSON reader.
    internal sealed class ResidentVocabulary
    {
        readonly Dictionary<string,string> words=new Dictionary<string,string>(StringComparer.Ordinal);
        internal int Count { get { return words.Count; } }

        string Label(string text)
        {
            if(string.IsNullOrEmpty(text) || text.Length>128)return text;
            if(words.TryGetValue(text,out var known))return known;
            if(words.Count<4096)words.Add(text,text);
            return text;
        }

        internal void Share(ActorData person)
        {
            person.asset_id=Label(person.asset_id);
            person.favorite_food=Label(person.favorite_food);
            var traits=person.saved_traits;
            if(traits!=null && traits.Count<=16 && traits.GetType()==typeof(List<string>))
                for(int i=0;i<traits.Count;i++)
                {
                    string shared=Label(traits[i]);
                    if(!ReferenceEquals(shared,traits[i]))traits[i]=shared;
                }
            var bag=person.inventory?.dict;
            if(bag==null || bag.Count!=1 || bag.GetType()!=typeof(Dictionary<string,ResourceContainer>))return;
            var it=bag.GetEnumerator();
            if(!it.MoveNext())return;
            var pair=it.Current;
            it.Dispose();
            var stock=pair.Value;
            if(!ReferenceEquals(stock.id,pair.Key) && stock.id==pair.Key)
                bag[pair.Key]=new ResourceContainer(pair.Key,stock.amount);
        }
    }
}
