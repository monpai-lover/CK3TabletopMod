"""Verify a saved CK3Bench world independently of the in-game ledger."""
import argparse
import codecs
import re
from collections import Counter
import json
from pathlib import Path
import zlib


def decoded_chunks(path):
    """Stream a compressed normal save or the game's plain JSON autosave."""
    if path.suffix == '.wbax':
        with path.open('r', encoding='utf-8-sig') as source:
            while part := source.read(1024*1024):
                yield part
        return
    stream = zlib.decompressobj()
    utf8 = codecs.getincrementaldecoder('utf-8-sig')()
    with path.open('rb') as source:
        while part := source.read(65536):
            while part:
                yield utf8.decode(stream.decompress(part, 1024 * 1024))
                part = stream.unconsumed_tail
    if not stream.eof or stream.unused_data:
        raise ValueError(f'Damaged or trailing zlib data in {path}')
    yield utf8.decode(stream.flush(), final=True)


def scan(path, visit):
    # WorldBox writes the top-level actors array as objects. Retain the rest of
    # the save for checking references, never all the ActorData dictionaries.
    parts = decoded_chunks(path)
    prefix = ''
    for piece in parts:
        start = max(0, len(prefix) - 128)
        prefix += piece
        match = re.compile(r'(?<!\\)"actors_data"\s*:\s*\[').search(prefix, start)
        if match:
            block, prefix = prefix[match.end():], prefix[:match.end()]
            break
    else:
        raise ValueError('Missing actors_data')
    decoder = json.JSONDecoder()
    offset = 0
    first = True
    while True:
        try:
            pos = json.decoder.WHITESPACE.match(block, offset).end()
            if block[pos] == ']':
                return json.loads(prefix + block[pos:] + ''.join(parts))
            if not first:
                if block[pos] != ',':
                    raise ValueError('Missing actor delimiter')
                pos = json.decoder.WHITESPACE.match(block, pos + 1).end()
            record, end = decoder.raw_decode(block, pos)
        except (json.JSONDecodeError, IndexError) as exc:
            following = next(parts, None)
            if following is None:
                raise ValueError('Invalid or incomplete actor record') from exc
            block, offset = block[offset:] + following, 0
            continue
        visit(record)
        first, offset = False, end


def check(path, minimum):
    tables = (('family', 'families'), ('subspecies', 'subspecies'), ('cityID', 'cities'),
              ('civ_kingdom_id', 'kingdoms'), ('homeBuildingID', 'buildings'), ('army', 'armies'))
    references = {key: Counter() for key, _ in tables}
    people, claims, couples = set(), Counter(), {}
    citizens = records = with_traits = with_parents = with_friend = empty_bag = 0

    extended = bad_fields = bench = bread = carriers = 0

    def visit(a):
        nonlocal extended, bad_fields, bench, bread, carriers
        if any(a.get('custom_data_'+k) is not None for k in ('int','long','float','bool','string','flags')):
            extended += 1
        ids = a.get('custom_data_long') or {}
        labels = a.get('custom_data_string') or {}
        if 'ck3bench_resident_id' in ids or 'ck3bench_nickname' in labels:
            bench += 1
            if ids.get('ck3bench_resident_id') != a['id'] or labels.get('ck3bench_nickname') != '住民·'+str(a['id']):
                bad_fields += 1
        nonlocal citizens, records, with_traits, with_parents, with_friend, empty_bag
        records += 1
        if a.get('best_friend_id', -1) >= 0:
            with_friend += 1
        bag = a.get('inventory')
        stack = (((bag or {}).get('dict') or {}).get('bread') or {})
        if stack.get('id') == 'bread' and stack.get('amount', 0)>0:
            bread += stack['amount']
            carriers += 1
        if bag and bag.get('dict') == {} and bag.get('last_item_to_render') is None:
            empty_bag += 1
        if a.get('saved_traits'):
            with_traits += 1
        if a.get('parent_id_1', -1) >= 0 and a.get('parent_id_2', -1) >= 0:
            with_parents += 1
        people.add(a['id'])
        if a.get('saved_items'):
            claims.update(a['saved_items'])
        if a.get('lover', -1) >= 0:
            couples[a['id']] = a['lover']
        if a.get('cityID', -1) >= 0 and a.get('civ_kingdom_id', -1) >= 0:
            citizens += 1
        for k, count in references.items():
            if a.get(k, -1) >= 0:
                count[a[k]] += 1

    file = path/'map.wbox'
    data = scan(file if file.is_file() else path/'map.wbax', visit)
    stats = data['mapStats']
    items = data.get('items') or []
    item_ids = {item['id'] for item in items}
    armies = data.get('armies') or []
    issues = {
        'duplicateArmyIds': len(armies) - len({x['id'] for x in armies}),
        'duplicateIds': records - len(people), 'wrongExtensionOwner': bad_fields,
        'duplicateFamilyIds': len(data.get('families', [])) - len({f['id'] for f in data.get('families', [])}),
        'wrongPopulation': int(stats['population'] != records),
        'invalidNextId': int(stats['id_unit'] <= max(people, default=-1)),
        'underMinimum': max(0, minimum - citizens),
        'duplicateGear': sum(n - 1 for n in claims.values()),
        'duplicateItemIds': len(items) - len(item_ids),
        'missingGear': len(claims.keys() - item_ids),
        'brokenPairs': sum(i == mate or couples.get(mate) != i for i, mate in couples.items()),
    }
    for key, table in tables:
        known = {x['id'] for x in data.get(table, [])}
        issues['missing_' + key] = sum(n for val,n in references[key].items() if val not in known)
    for key, known in (('id_city',{x['id'] for x in data.get('cities', [])}),
                       ('id_kingdom',{x['id'] for x in data.get('kingdoms', [])}),
                       ('id_captain',people)):
        issues['army_'+key] = sum(row.get(key,-1)>=0 and row[key] not in known for row in armies)
    world={k:data.get(k) for k in ('width','height','saveVersion')}
    world.update({k:stats.get(k) for k in ('id_unit','world_time')})
    return {'map': world, 'armies': len(armies), 'actors': records, 'citizensWithCity': citizens, 'marriedActors': len(couples),
            'families': len(data.get('families', [])), 'inFamilies': sum(references['family'].values()),
            'withBestFriendId': with_friend, 'emptyBag': empty_bag, 'breadInBags': bread, 'breadCarriers': carriers,
            'withExtensions': extended, 'syntheticHistories': bench,
            'withParents': with_parents, 'withTraits': with_traits, 'equippedItems': len(claims), 'items': len(items),
            'issues': issues, 'ok': not any(issues.values())}



def validate_png(path, expected):
    """Check the full chunk stream, its checksums and the unscaled dimensions."""
    import struct
    with path.open('rb') as f:
        if f.read(8)!=b'\x89PNG\r\n\x1a\n':
            raise ValueError('PNG signature')
        size=None
        image_bytes=0
        while True:
            n,tag=struct.unpack('>I4s',f.read(8))
            if n>path.stat().st_size - f.tell() - 4:
                raise ValueError('Short PNG chunk')
            crc=zlib.crc32(tag)
            if size is None:
                if n!=13 or tag!=b'IHDR':
                    raise ValueError('PNG header')
                buf=f.read(n)
                crc=zlib.crc32(buf,crc)
                size=struct.unpack('>II',buf[:8])
                if size!=expected or min(size)<1:
                    raise ValueError('Wrong preview dimensions')
            else:
                if tag==b'IHDR':
                    raise ValueError('Duplicate header')
                if tag==b'IDAT':
                    image_bytes+=n
                remain=n
                while remain:
                    block=f.read(min(1048576,remain))
                    if not block:raise ValueError('Truncated preview')
                    remain-=len(block)
                    crc=zlib.crc32(block,crc)
            if struct.unpack('>I',f.read(4))[0]!=(crc&0xffffffff):
                raise ValueError('PNG checksum')
            if tag==b'IEND':
                if n or not image_bytes or f.read(1):
                    raise ValueError('PNG trailer')
                return list(size)


def check_files(path,result):
    """Opt-in audit for complete, closed WorldBox save folders."""
    import sqlite3
    import struct
    files=result['files']={}
    issues=result['issues']
    world=result['map']
    for key in ('metadata','statistics','preview','thumbnail'):
        issues[key]=0
    if sum(int((path/n).is_file()) for n in ('map.wbox','map.wbax'))!=1:
        issues['mapFiles']=1
    try:
        meta=json.loads((path/'map.meta').read_text(encoding='utf-8-sig'))
        stats=meta['mapStats']
        if (meta['units']!=result['actors'] or stats['population']!=result['actors']
                or not 0<=meta.get('population',0)<=meta['units']
                or any(world[k]!=meta[k] for k in ('width','height','saveVersion'))
                or any(world[k]!=stats.get(k) for k in ('world_time','id_unit'))):
            raise ValueError('Metadata disagrees with map')
        files['units']=meta['units']
        files['population']=meta.get('population',0)
    except (OSError,KeyError,ValueError,TypeError,AttributeError):
        issues['metadata']=1
    try:
        db=(path/'map_stats.s3db').resolve(strict=True)
        conn=sqlite3.connect(db.as_uri()+'?mode=ro&immutable=1',uri=True)
        try:
            conn.execute('PRAGMA trusted_schema=OFF')
            files['tables']=conn.execute("SELECT COUNT(*) FROM sqlite_master WHERE type='table'").fetchone()[0]
            if files['tables']<1 or conn.execute('PRAGMA integrity_check').fetchall()!=[('ok',)]:
                raise ValueError('Statistics check failed')
            files['integrity_check']='ok'
        finally:
            conn.close()
    except (OSError,ValueError,sqlite3.Error):
        issues['statistics']=1
    for key,name,scale in (('preview','preview.png',64),('thumbnail','preview_small.png',0)):
        try:
            size=(world['width']*scale,world['height']*scale) if scale else (32,32)
            files[key]=validate_png(path/name,size)
        except (OSError,KeyError,ValueError,TypeError,struct.error):
            issues[key]=1
    result['ok']=not any(issues.values())
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('worlds', type=Path, nargs='+')
    parser.add_argument('--minimum', type=int, default=100000)
    parser.add_argument('--complete', action='store_true', help='Check the metadata, both PNGs and the statistics database too')
    args = parser.parse_args()
    results = {str(folder): check(folder, args.minimum) for folder in args.worlds}
    if args.complete:
        for folder in args.worlds:
            check_files(folder,results[str(folder)])
    print(json.dumps(results, indent=2, ensure_ascii=False))
    raise SystemExit(0 if all(res['ok'] for res in results.values()) else 1)
