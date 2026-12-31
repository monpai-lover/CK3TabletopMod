namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal static long DirectBlasts, GroupedVictims, BlastRuns;
        static bool canGroupBlasts;

        // Only the stock metadata counters can be updated together.
        // External hooks may inspect a census or change the next victim.
        static bool NativeLossCounters()
        {
            foreach(var type in new[] {
                typeof(City),typeof(Kingdom),typeof(Alliance),typeof(Religion),typeof(Subspecies),
                typeof(MetaObject<CityData>),typeof(MetaObject<KingdomData>),typeof(MetaObject<AllianceData>),
                typeof(MetaObject<ReligionData>),typeof(MetaObject<SubspeciesData>) })
                if(!ResidentGrid.Unmodified(type,"increaseDeaths"))return false;
            return ResidentGrid.Unmodified(typeof(City),nameof(City.setStatusDirty)) &&
                ResidentGrid.Unmodified(typeof(Kingdom),nameof(Kingdom.getAlliance)) &&
                ResidentGrid.Unmodified(typeof(Kingdom),nameof(Kingdom.hasAlliance));
        }

        // Keep the game's virtual counters, including alliance membership,
        // alive checks and the different sets of tracked causes. Only the
        // affiliation lookups and the scalar world totals are shared.
        static void AccountBlasts(Town town,Identity origin,int n)
        {
            town.City?.setStatusDirty();
            GroupedVictims+=n;
            BlastRuns++;
            if(n==1)
            {
                RecordDeath(town,origin.Subspecies,origin.Religion,AttackType.Explosion);
                return;
            }
            var w=World.world;
            var city=town.City;
            var nation=city?.kingdom;
            var kind=w.subspecies.get(origin.Subspecies);
            var faith=w.religions.get(origin.Religion);
            for(int i=0;i<n;i++)
            {
                city?.increaseDeaths(AttackType.Explosion);
                nation?.increaseDeaths(AttackType.Explosion);
                kind?.increaseDeaths(AttackType.Explosion);
                faith?.increaseDeaths(AttackType.Explosion);
            }
            w.game_stats.data.creaturesDied+=n;
            w.map_stats.deaths+=n;
            w.map_stats.deaths_explosion+=n;
            Deaths+=n;
        }

        internal readonly partial struct Resident
        {
            // A blast can reach thousands of people at once. For a plain
            // resident all the required facts fit in a single handle lookup
            // and a single read of the register. The native death counters
            // and flags are still updated for each individual, in hit order.
            internal bool TryExposedBlast(int damage)
            {
                var pending=default(BlastLosses);
                return TryExposedBlast(damage,false,ref pending);
            }

            internal bool TryExposedBlast(int damage,bool combine,ref BlastLosses pending)
            {
                var page=Checked;
                int at=Offset;
                if(page.Person(at)!=null)return false;
                var town=page.Owners==null ? page.Primary : page.Owners[at];
                int index=page.Rows[at].Index;
                if(town.Book.Read(index).House>=0)return false;
                DirectBlasts++;
                if((town.Conditions[index].Health-=damage)<=0 &&
                    !RemovePlain(page,at,town,AttackType.Explosion,combine,ref pending))
                {
                    pending.Flush();
                    DieDetailed(this,AttackType.Explosion);
                }
                return true;
            }

            internal bool TryPlainDeath(AttackType cause)
            {
                var page=Checked;
                int offset=Offset;
                if(page.Person(offset)!=null)return false;
                var town=page.Owners==null ? page.Primary : page.Owners[offset];
                var pending=default(BlastLosses);
                return RemovePlain(page,offset,town,cause,false,ref pending);
            }

            bool RemovePlain(Page page,int offset,Town town,AttackType cause,bool combine,ref BlastLosses pending)
            {
                ref var state=ref page.Rows[offset];
                int index=state.Index;
                ref readonly var entry=ref town.Book.Read(index);
                if (entry.Kin!=null || entry.House>=0 || entry.Gear!=null && entry.Gear.Length!=0) return false;
                var group=entry.Group;
                long id=entry.Id;
                if(combine)
                {
                    // Consecutive compact casualties can share their labels.
                    // Ordinary deaths keep the single-record event path.
                    long city=town.Unsettled?-1:town.City?.id??-1;
                    CK3KinRegister.RememberPacked(in entry,city,town.Realm,cause,
                        pending.SamePlace(town,group,city),ref pending.Place);
                }
                else KinLoss(this,cause);
                EndPartnership(id,entry.Lover);

                LeaveAddress();
                if(!combine)
                {
                    Change(realms,town.Realm,-1);
                    Change(cultures,group.Culture,-1);
                    Change(languages,group.Language,-1);
                    Change(religions,group.Religion,-1);
                    Change(species,group.Subspecies,-1);
                }
                if(entry.Sex==ActorSex.Male)town.Males--;
                if(state.Child)town.Children--;
                if(state.Hungry)town.Hungry--;

                int last=town.Count-1;
                people.Remove(id);
                if(last!=index)
                {
                    var other=town.Members[last];
                    town.Conditions[index]=town.Conditions[last];
                    other.Index=index;
                    town.Members[index]=other;
                }
                town.Book.ReplaceWithLast(index,last);
                town.Members.RemoveAt(last);
                Compressed--;
                if(page.Route(offset)!=null)town.Vacancies=true;
                Retire();
                PlainDeaths++;
                if(combine)pending.Include(town,group);
                else
                {
                    town.City?.setStatusDirty();
                    RecordDeath(town,group.Subspecies,group.Religion,cause);
                }
                return true;
            }
        }
    }
}
