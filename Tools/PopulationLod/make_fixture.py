"""Create a repeatable stress save from a copy of a WorldBox 0.51.x world.
No saved actors are pre-classified as virtual. Both A and B load this same file.
"""
import argparse
import collections
import json
from pathlib import Path
import random
import zlib


def build(source, dest, population, normalize, paired=False, varied=False, kin=False, social=False, history_percent=0, provisions=0, arrival_max_age=55):
    if type(arrival_max_age) is not int or not 18 <= arrival_max_age <= 55:
        raise ValueError("arrival_max_age must be an integer between 18 and 55")
    if kin and arrival_max_age != 55:
        raise ValueError("Family fixtures use the fixed parent/child age ranges")
    if not isinstance(provisions,int) or not 0 <= provisions <= 15:
        raise ValueError("provisions must be a count from 0 to 15")
    if not 0 <= history_percent <= 100:
        raise ValueError('history_percent must be between 0 and 100')
    if dest.resolve() == source.resolve() or (dest / 'map.wbox').exists():
        raise SystemExit('Choose a new output directory')
    original = zlib.decompress((source/'map.wbox').read_bytes()).decode('utf-8-sig')
    data = json.loads(original)
    if normalize:
        # Only for baseline builds without Xia. Do not edit personal names,
        # historical labels, player text or opaque mod data in the fixture.
        for records in data.values():
            if not isinstance(records, list):
                continue
            for record in records:
                if not isinstance(record, dict):
                    continue
                for key in ('asset_id', 'species_id', 'creator_species_id', 'original_actor_asset'):
                    if record.get(key) == 'Xia':
                        record[key] = 'human'
                if record.get('name_template_set') == 'Xia_default_set':
                    record['name_template_set'] = 'human_default_set'
        # The second map also depends on an optional war definition. Retain
        # every war ID and participant in the isolated copy.
        for war in data.get('wars', []):
            if war.get('war_type') == 'aw_normal_war':
                war['war_type'] = 'normal'
        for item in data.get('items', []):
            if item.get('asset_id') in ('ji', 'ge'):
                item['asset_id'] = 'spear_stone'
    residents = data['actors_data']
    stats = data['mapStats']
    rng = random.Random(12626)
    residents_by_town = collections.defaultdict(list)
    for person in residents:
        if person.get('cityID', -1) > 0 and person.get('civ_kingdom_id', -1) > 0:
            residents_by_town[person['cityID']].append(person)
    before = sum(map(len, residents_by_town.values()))
    if not 0 < before <= population:
        raise SystemExit('The source must have residents and must fit the target')
    towns = sorted(residents_by_town)
    start = max(stats['id_unit'], max(p['id'] for p in residents)+1)
    if paired or kin:
        # Preserve existing ships in the source without turning them into
        # templates for people. Only pair adults of the same city and species.
        for town, actors in residents_by_town.items():
            residents_by_town[town] = [a for a in actors if a.get('subspecies', -1) >= 0
                                       and not a['asset_id'].startswith('boat_')]
        towns = [t for t in towns if residents_by_town[t]]
        if not towns:
            raise ValueError('Could not find settlement templates')
    # The optional mixed fixture varies the cost of the actor data without
    # changing the demographic random stream or taking a second copy of gear.
    physical = ('strong', 'tough', 'attractive', 'ugly')
    personality = ('wise', 'content', 'honest', 'ambitious')
    meals = ('bread', 'berries', 'mushrooms')

    def generate(offset, base=None):
        # *Real* native save records. Unique IDs, varying age, clothing, city,
        # subspecies, sex, skin, name and valid positions from the source town.
        if base is None:
            base = rng.choice(residents_by_town[towns[offset % len(towns)]])
        person = {k: base[k] for k in ('x','y','cityID','civ_kingdom_id','asset_id',
                  'subspecies','phenotype_index','phenotype_shade','culture',
                  'language','religion') if k in base}
        person.update(id=start + offset, profession=2, sex=rng.randrange(2),
                      name='居民' + str(start + offset), saved_traits=[],
                      created_time=stats['world_time']-rng.random()*59.99,
                      age_overgrowth=rng.randrange(7,arrival_max_age+1), health=95, mana=50,
                      nutrition=rng.randrange(74,101), happiness=85, stamina=100)
        if varied and offset % 4:
            person['saved_traits'] = [physical[(offset//4) % 4],personality[(offset//16) % 4]]
            person['experience'] = 1 + offset % 7
            person['loot'] = offset % 5
            if offset % 5 == 0:
                person['favorite_food'] = meals[(offset//5) % 3]
        if (offset*37) % 100 < history_percent:
            # Match the shape and cardinality of the five extension tables
            # in a modded save. The keys are synthetic and intentionally do
            # not opt any resident into another mod's gameplay systems.
            identity = person['id']
            person['custom_data_int'] = {'ck3bench_'+k:(identity//(i+1))%97
                                         for i,k in enumerate(('trade','rank','years','generation'))}
            person['custom_data_long'] = dict(ck3bench_resident_id=identity,ck3bench_origin=person['cityID'],
                                              ck3bench_country=person['civ_kingdom_id'],ck3bench_mentor=-1)
            if offset % 3:
                person['custom_data_float'] = {'ck3bench_skill':(identity % 320)/16,
                                               'ck3bench_learning':(identity % 73)/8}
            person['custom_data_bool'] = {'ck3bench_'+k:bool(identity & (1 << i))
                                          for i,k in enumerate(('member','arrived','private','adult','history'))}
            person['custom_data_string'] = dict(ck3bench_nickname='住民·'+str(identity),
                                                ck3bench_house='族'+str(identity%270),
                                                ck3bench_status='在册',ck3bench_note='')
        return person

    added = population - before
    # Keep about 40% of arrivals in 5-person families, close to the share
    # of family membership in the source world. Generate real FamilyData
    # records before streaming the actors. Never create extra clans. Only --social generates extra gear.
    groups = added * 2 // 25 if kin else 0
    if social and not groups:
        raise ValueError('Use --social with --kin and at least 13 additional people')
    if social:
        # Real unique objects for one adult in each new family. Do not give
        # another actor an existing item or create relationships with originals.
        items = data.setdefault('items', [])
        first_item = max(stats.get('id_item', 1), 1 + max((e['id'] for e in items), default=0))
        stats['id_item'] = first_item + groups
        for i in range(groups):
            items.append(dict(id=first_item+i, durability=100, asset_id='spear_stone', by=None,
                              material='', created_time=max(0.0,stats['world_time']-8*60)))
    if groups:
        families = data.setdefault('families', [])
        first = max(stats.get('id_family', 1), 1 + max((f['id'] for f in families), default=0))
        stats['id_family'] = first + groups
        stats['familiesCreated'] = stats.get('familiesCreated', len(families)) + groups
        labels = {kind:{s['id']:s.get('name','') for s in data.get(kind,[])}
                  for kind in ('cities','kingdoms','subspecies')}

        def template(i):
            residents = residents_by_town[towns[i % len(towns)]]
            return residents[(i // len(towns)) % len(residents)]

        for i in range(groups):
            p = template(i)
            actor = start + i*5
            city, realm, sub = p['cityID'], p['civ_kingdom_id'], p['subspecies']
            families.append(dict(id=first+i, name='家'+str(first+i), total_births=3,
                                 main_founder_id_1=actor, main_founder_id_2=actor+1,
                                 founder_actor_name_1='居民'+str(actor),
                                 founder_actor_name_2='居民'+str(actor+1),
                                 founder_city_id=city, founder_city_name=labels['cities'][city],
                                 founder_kingdom_id=realm, founder_kingdom_name=labels['kingdoms'][realm],
                                 subspecies_id=sub, subspecies_name=labels['subspecies'][sub],
                                 species_id=p['asset_id'], color_id=1, original_color_id=1,
                                 created_time=max(0.0,stats['world_time']-14*60)))

    def additional():
        for i in range(groups):
            base = template(i)
            father = start + 5*i
            for member in range(5):
                a = generate(5*i+member,base)
                a['family'] = first+i
                if social and member == 0:
                    a['saved_items'] = [first_item+i]
                if member < 2:
                    a.update(sex=member, lover=father+1-member, births=3,
                             age_overgrowth=33 + (i+member)%12)
                else:
                    a.update(parent_id_1=father+1, parent_id_2=father, ancestor_family=first+i,
                             generation=2, age_overgrowth=13-4*(member-2)+(i%2))
                yield a
        if not paired:
            for offset in range(groups*5,added):
                yield generate(offset)
            return
        # A bounded matching table keeps the generator streaming. Unmatched
        # singles at the end retain their own IDs and all original attributes.
        waiting = {}
        for offset in range(groups*5,added):
            actor = generate(offset)
            if actor['age_overgrowth'] < 18 or rng.randrange(5) == 0:
                yield actor
                continue
            group = (actor['cityID'], actor['asset_id'], actor['subspecies'])
            other = waiting.pop(group, None)
            if other is None:
                waiting[group] = actor
                continue
            actor['sex'] = 1 - other['sex']
            actor['lover'], other['lover'] = other['id'], actor['id']
            yield other
            yield actor
        yield from waiting.values()

    def enriched():
        if not social:
            yield from additional()
            return
        friends = {}
        for a in additional():
            offset = a['id']-start
            if offset % 7 < 2:
                a['inventory'] = {'dict':{}}
            if offset % 4 >= 2:
                yield a
                continue
            group = (a['cityID'],a['asset_id'],a['subspecies'])
            other = friends.pop(group,None)
            if other is None:
                friends[group] = a
                continue
            a['best_friend_id'], other['best_friend_id'] = other['id'], a['id']
            yield other
            yield a
        yield from friends.values()

    stats['id_unit'] = start + added
    stats['population'] = len(residents) + added
    stats['name'] = 'CK3 人口压力测试 ' + str(population)
    if len(set(a['id'] for a in residents)) != len(residents):
        raise ValueError('The original save contains duplicate actor IDs')
    # Write each additional resident directly to the same native array, so
    # a million-person fixture does not need a million Python dictionaries.
    dest.mkdir(parents=True, exist_ok=True)
    encoder = json.JSONEncoder(ensure_ascii=False, separators=(',', ':')).encode
    marker = '__ck3_fixture_actors__'
    data['actors_data'] = marker
    left, right = encoder(data).split(encoder(marker))
    compressor = zlib.compressobj(3)
    with (dest/'map.wbox').open('xb') as output:
        def write(text):
            output.write(compressor.compress(text.encode('utf-8')))
        write(left)
        write(encoder(residents)[:-1])
        for person in enriched():
            if provisions:
                # A native, exhaustible inventory for new settlers. This does
                # not replenish old actors or change any city or world law.
                person['inventory'] = {'dict': {'bread': {'id':'bread','amount':provisions}}}
            write(',' + encoder(person))
        write(']' + right)
        output.write(compressor.flush())
    if arrival_max_age != 55:
        print(f'Younger cohort, initial age offsets 7..{arrival_max_age}, previous inhabitants unchanged')
    print(f'Original {before}, added {population-before}, city residents {population}, '
          f'actors {len(residents)+added}, cities {len(towns)}, id_unit {stats["id_unit"]}')


if __name__ == '__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('source', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--population', type=int, default=105000)
    parser.add_argument('--normalize-xia', action='store_true',
                        help='Legacy benchmarks only: substitute human for Xia and map AW3 polearms and war type')
    parser.add_argument('--paired', action='store_true',
                        help='Include reciprocal adult partner links in added townspeople')
    parser.add_argument('--varied', action='store_true',
                        help='Give three of four additional citizens two native traits, experience and other history')
    parser.add_argument('--kin', action='store_true',
                        help='Give 40 percent of arrivals two founders and three children per native family')
    parser.add_argument('--social', action='store_true',
                        help='With --kin add unique equipment to one parent, friendships and empty bags')
    parser.add_argument('--history-percent',type=int,default=0,
                        help='Percent of added citizens with per-person synthetic mod data, 0 to 100')
    parser.add_argument('--provisions',type=int,default=0,
                        help='Initial native bread per new arrival, 0 (default) to 15. Existing actors unchanged.')
    parser.add_argument('--arrival-max-age',type=int,default=55,
                        help='Initial age offset for new settlers is 7..N, N=18..55. Existing ages and lifespans stay unchanged.')
    args=parser.parse_args()
    build(args.source, args.destination, args.population, args.normalize_xia, args.paired, args.varied, args.kin, args.social, args.history_percent, args.provisions, args.arrival_max_age)
