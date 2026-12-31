"""Small synthetic tests. No game, fixture or user data required."""
import json
from pathlib import Path
import tempfile
import unittest
import zlib
from check_save import check, scan
from make_fixture import build


def world():
    return dict(
        mapStats=dict(id_unit=3, population=2, world_time=900.0, id_item=10),
        actors_data=[dict(id=i, cityID=1, civ_kingdom_id=1, subspecies=1, asset_id='human',
                          x=2, y=3, profession=2, lover=3-i, saved_items=[i+1]) for i in (1, 2)],
        cities=[dict(id=1)], kingdoms=[dict(id=1)], subspecies=[dict(id=1)],
        items=[dict(id=2), dict(id=3)]
    )


def put(folder, data, plain=False):
    encoded=json.dumps(data,ensure_ascii=False).encode('utf-8')
    file=folder/('map.wbax' if plain else 'map.wbox')
    file.write_bytes(encoded if plain else zlib.compress(encoded))
    return file


class FixtureTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.data=world()
        self.file=put(self.root,self.data)

    def test_load_guard_excludes_warmup(self):
        root=Path(__file__).parent
        probe=(root/'Benchmark.cs.txt').read_text(encoding='utf-8-sig')
        launch=(root/'run.ps1').read_text(encoding='utf-8-sig')
        # A log scan alone races the very first warm-up. Both processes
        # must acquire the same one-time marker before either can proceed.
        self.assertIn('load-boundary.lock',probe)
        self.assertIn('load-boundary.lock',launch)
        self.assertIn('FileMode.CreateNew',probe)
        self.assertIn('[IO.FileMode]::CreateNew',launch)
        self.assertLess(probe.index('if(!ClaimWarmup())'),probe.index('Begin();return;'))
        self.assertLess(launch.index('[IO.FileMode]::CreateNew'),launch.index('Stop-Process -InputObject'))
        self.assertNotIn('Remove-Item',launch[launch.index('[IO.FileMode]::CreateNew'):])

    def test_new_arrival_ages_are_isolated_and_repeatable(self):
        self.data['actors_data'][0]['age_overgrowth']=76
        self.data['worldLaws']={'hunger':True,'old_age':True,'civ_babies':True}
        put(self.root,self.data)
        for cap in (35,55):
            folder=self.root/f'settlers-{cap}'
            build(self.root,folder,1502,False,paired=True,arrival_max_age=cap)
            raw=zlib.decompress((folder/'map.wbox').read_bytes())
            saved=json.loads(raw)
            self.assertEqual(saved['actors_data'][:2],self.data['actors_data'])
            self.assertEqual(saved['worldLaws'],self.data['worldLaws'])
            residents={a['id']:a for a in saved['actors_data'][2:]}
            self.assertEqual(len(residents),1500)
            self.assertEqual(set(a['age_overgrowth'] for a in residents.values()),set(range(7,cap+1)))
            for a in residents.values():
                if 'lover' in a:
                    self.assertGreaterEqual(a['age_overgrowth'],18)
                    self.assertEqual(residents[a['lover']]['lover'],a['id'])
            if cap==55:
                default=self.root/'default-ages'
                build(self.root,default,1502,False,paired=True)
                self.assertEqual(zlib.decompress((default/'map.wbox').read_bytes()),raw)
        for cap in (6,15,56,19.5,False):
            with self.assertRaises(ValueError):
                build(self.root,self.root/'bad-age',102,False,paired=True,arrival_max_age=cap)
        with self.assertRaises(ValueError):
            build(self.root,self.root/'kin-age',102,False,kin=True,arrival_max_age=30)

    def test_provisions_are_finite_individual_stacks(self):
        self.data['worldLaws']={'hunger':True,'old_age':True}
        put(self.root,self.data)
        for amount in (0,1,4):
            folder=self.root/('supply-'+str(amount))
            build(self.root,folder,102,False,paired=True,provisions=amount)
            saved=json.loads(zlib.decompress((folder/'map.wbox').read_bytes()))
            self.assertEqual(saved['worldLaws'],self.data['worldLaws'])
            records=saved['actors_data']
            self.assertEqual(records[:2],self.data['actors_data'])
            self.assertEqual(len(records),102)
            for actor in records[2:]:
                if amount:
                    self.assertEqual(actor['inventory'],{'dict':{'bread':{'id':'bread','amount':amount}}})
                else:
                    self.assertNotIn('inventory',actor)
        for n in (-1,16):
            with self.assertRaises(ValueError):
                build(self.root,self.root/'bad-rations',102,False,provisions=n)

    def test_extensions_preserve_population_and_originals(self):
        for share in (0,25,100):
            out=self.root/('records-'+str(share))
            build(self.root,out,502,False,True,True,True,True,share)
            archive=check(out,502)
            self.assertTrue(archive['ok'])
            self.assertEqual(archive['withExtensions'],5*share)
            people=[]
            scan(out/'map.wbox',people.append)
            self.assertEqual(people[:2],self.data['actors_data'])
            updated=[p for p in people if 'custom_data_long' in p]
            self.assertEqual(len(updated),5*share)
            for p in updated:
                self.assertEqual(p['custom_data_long']['ck3bench_resident_id'],p['id'])
                self.assertEqual(p['custom_data_long']['ck3bench_origin'],p['cityID'])
                self.assertEqual(p['custom_data_string']['ck3bench_nickname'],'住民·'+str(p['id']))
                self.assertIsInstance(p['custom_data_bool']['ck3bench_private'],bool)
                self.assertEqual(len(p['custom_data_int']),4)
        with self.assertRaises(ValueError):
            build(self.root,self.root/'bad',102,False,history_percent=101)
        # A broken payload cannot pass merely because the actor survived.
        records=[p for p in people if p.get('custom_data_long')]
        records[0]['custom_data_long']['ck3bench_resident_id']=-2
        damaged=dict(self.data,actors_data=people)
        put(self.root,damaged)
        self.assertEqual(check(self.root,2)['issues']['wrongExtensionOwner'],1)

    def test_mixed_map_uses_same_ids_and_pairs_and_preserves_originals(self):
        raw=self.file.read_bytes()
        sets=[]
        for varied in (False,True):
            target=self.root/str(varied)
            build(self.root,target,102,False,paired=True,varied=varied)
            self.assertTrue(check(target,102)['ok'])
            people=[]
            scan(target/'map.wbox',people.append)
            self.assertEqual(people[:2],self.data['actors_data'])
            new=people[2:]
            self.assertEqual(len(new),100)
            self.assertEqual(sum(bool(a['saved_traits']) for a in new),75 if varied else 0)
            self.assertGreater(sum('lover' in a for a in new),20)
            self.assertFalse(any(a.get('saved_items') for a in new))
            sets.append({a['id']:(a['created_time'],a['sex'],a.get('lover')) for a in new})
        self.assertEqual(*sets)
        self.assertEqual(raw,self.file.read_bytes())

    def test_xia_survives_fixtures_and_legacy_mode_keeps_names(self):
        for person in self.data['actors_data']:
            person.update(asset_id='Xia', name='Xia', custom_name=True)
        self.data['subspecies'][0]['species_id']='Xia'
        self.data['cultures']=[dict(creator_species_id='Xia', original_actor_asset='Xia',
                                    name_template_set='Xia_default_set', name='Xia dynasty')]
        raw=put(self.root,self.data).read_bytes()
        for legacy,expected in ((False,'Xia'),(True,'human')):
            target=self.root/expected
            build(self.root,target,12,legacy)
            result=json.loads(zlib.decompress((target/'map.wbox').read_bytes()))
            self.assertEqual({a['asset_id'] for a in result['actors_data']},{expected})
            self.assertEqual(result['actors_data'][0]['name'],'Xia')
            self.assertEqual(result['subspecies'][0]['species_id'],expected)
            culture=result['cultures'][0]
            self.assertEqual(culture['name'],'Xia dynasty')
            self.assertEqual(culture['original_actor_asset'],expected)
            self.assertEqual(culture['creator_species_id'],expected)
            self.assertEqual(culture['name_template_set'],expected+'_default_set')
        self.assertEqual(self.file.read_bytes(),raw)

    def test_kin_fixtures_preserve_source_and_links(self):
        raw=self.file.read_bytes()
        out=self.root/'kin'
        build(self.root,out,502,False,paired=True,varied=True,kin=True)
        records=[]
        state=scan(out/'map.wbox',records.append)
        self.assertEqual(self.file.read_bytes(),raw)
        self.assertEqual(records[:2],self.data['actors_data'])
        people={a['id']:a for a in records}
        self.assertEqual(len(people),502)
        self.assertTrue(check(out,502)['ok'])
        self.assertEqual(len(state['families']),40)
        self.assertGreater(state['mapStats']['id_family'],max(f['id'] for f in state['families']))
        for f in state['families']:
            first=people[f['main_founder_id_1']]
            second=people[f['main_founder_id_2']]
            self.assertEqual((first['lover'],second['lover']),(second['id'],first['id']))
            self.assertEqual((first['births'],second['births']),(3,3))
            children=[p for p in records if p.get('family')==f['id'] and p.get('generation')==2]
            self.assertEqual(len(children),3)
            for p in children:
                self.assertEqual(p['ancestor_family'],f['id'])
                self.assertEqual({p['parent_id_1'],p['parent_id_2']},{first['id'],second['id']})
                self.assertTrue(all(p[key]==first[key]==second[key] for key in
                                    ('family','cityID','civ_kingdom_id','subspecies','asset_id')))
                self.assertGreaterEqual(min(first['age_overgrowth'],second['age_overgrowth'])-
                                        p['age_overgrowth'],18)

    def test_rich_citizens_have_distinct_weapons_and_friends(self):
        raw=self.file.read_bytes()
        out=self.root/'social'
        build(self.root,out,502,False,paired=True,varied=True,kin=True,social=True)
        self.assertTrue(check(out,502)['ok'])
        records=[]
        data=scan(out/'map.wbox',records.append)
        self.assertEqual(raw,self.file.read_bytes())
        self.assertEqual(records[:2],self.data['actors_data'])
        self.assertEqual(data['items'][:2],self.data['items'])
        self.assertEqual(len(data['items']),42)
        self.assertGreater(data['mapStats']['id_item'],max(i['id'] for i in data['items']))
        people={a['id']:a for a in records[2:]}
        gear=[e for a in people.values() for e in a.get('saved_items',[])]
        self.assertEqual(set(gear),{e['id'] for e in data['items'][2:]})
        self.assertEqual(len(gear),40)
        self.assertTrue(all(a['age_overgrowth']>=18 for a in people.values() if a.get('saved_items')))
        friends=[a for a in people.values() if 'best_friend_id' in a]
        self.assertGreater(len(friends),180)
        self.assertGreater(sum(a.get('inventory')=={'dict':{}} for a in people.values()),120)
        for a in friends:
            friend=people[a['best_friend_id']]
            self.assertEqual(a['id'],friend['best_friend_id'])
            self.assertNotEqual(a['id'],friend['id'])
            self.assertEqual((friend['cityID'],friend['subspecies']),(a['cityID'],a['subspecies']))

    def test_missing_army_links_fail_independently(self):
        self.data["armies"]=[dict(id=4,id_city=1,id_kingdom=1,id_captain=1)]
        self.data["actors_data"][0]["army"]=4
        def validate():
            put(self.root,self.data)
            return check(self.root,2)
        self.assertTrue(validate()['ok'])
        for k in ('id_city','id_kingdom','id_captain'):
            self.data["armies"][0][k]=999
            r=validate()
            self.assertFalse(r['ok'])
            self.assertEqual(r["issues"]["army_"+k],1)
            self.data["armies"][0][k]=-1
            self.assertTrue(validate()['ok'])
        self.data["actors_data"][0]["army"]=5
        self.assertEqual(validate()["issues"]["missing_army"],1)
        self.data["actors_data"][0]["army"]=4
        self.data["armies"].append(dict(id=4))
        self.assertEqual(validate()["issues"]["duplicateArmyIds"],1)

    def test_companion_files_and_integrity(self):
        import sqlite3
        import struct
        from check_save import check_files
        self.data.update(width=1,height=1,saveVersion=23)
        put(self.root,self.data)
        meta=dict(width=1,height=1,saveVersion=23,units=2,population=2,mapStats=self.data['mapStats'])
        metadata=self.root/'map.meta'
        metadata.write_text(json.dumps(meta),encoding='utf-8')
        db=self.root/'map_stats.s3db'
        c=sqlite3.connect(db)
        try:
            c.execute("CREATE TABLE cities (ID INTEGER PRIMARY KEY)")
            c.commit()
        finally:
            c.close()
        def image(filename,width):
            def chunk(tag,body):
                return struct.pack('>I',len(body))+tag+body+struct.pack('>I',zlib.crc32(tag+body)&0xffffffff)
            raw=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',width,width,8,6,0,0,0))
            raw+=chunk(b'IDAT',zlib.compress(b'\0'*(width*(1+4*width))))+chunk(b'IEND',b'')
            (self.root/filename).write_bytes(raw)
        image('preview.png',64)
        image('preview_small.png',32)
        result=check(self.root,2)
        report=check_files(self.root,result)
        self.assertTrue(report['ok'])
        self.assertEqual(report['files']['tables'],1)
        meta['units']=4
        metadata.write_text(json.dumps(meta),encoding='utf-8')
        image('preview.png',60)
        (self.root/'preview_small.png').write_bytes(b'\x89PNG\r\n\x1a\n')
        db.write_bytes(b'broken database')
        report=check_files(self.root,check(self.root,2))
        self.assertFalse(report['ok'])
        for key in ('metadata','preview','thumbnail','statistics'):
            self.assertGreater(report['issues'][key],0)

    def test_gear_and_pair_errors(self):
        self.assertTrue(check(self.root,2)['ok'])
        self.data['actors_data'][1].update(lover=-1, saved_items=[2,7])
        self.data['items'].append(dict(id=2))
        put(self.root,self.data)
        result=check(self.root,2)
        self.assertFalse(result['ok'])
        for key in ('brokenPairs','duplicateGear','missingGear','duplicateItemIds'):
            self.assertEqual(result['issues'][key],1,key)

    def test_system_samples_continue_through_save_only(self):
        from chart import system_samples
        self.assertEqual(system_samples(self.root), {})
        text = ['utc,systemBusyPermille,logWriteUtc,timing']
        def add(second, busy, log_second, label):
            text.append(f'2026-01-01T00:00:{second:02d}.2500000Z,{busy},'
                        f'2026-01-01T00:00:{log_second:02d}.0000000Z,{label}')
        add(0, 450, 0, 'autoSeconds')
        add(1, 320, 1, 'start town')
        add(2, 375, 1, 'start town')
        add(3, 490, 3, 'autoSeconds')
        add(4, -1, 3, 'autoSeconds')
        add(5, 285, 3, 'autoSeconds')
        add(6, 333, 6, 'end town')
        add(7, 770, 7, 'autoSeconds')
        add(8, 252, 8, 'warm zoom')
        add(9, 360, 9, 'start zoom')
        add(10, 610, 10, 'saveSeconds')
        add(11, 302, 11, 'PASS')
        add(12, 482, 12, 'autoSeconds')
        (self.root/'system.csv').write_text('\n'.join(text),encoding='utf-8')
        self.assertEqual(system_samples(self.root), {
            'town': [[.25,32.0],[1.25,37.5],[2.25,49.0],[4.25,28.5]],
            'zoom': [[.25,36.0]]
        })

    def test_native_speed_and_full_population_samples(self):
        from frames import report
        p=self.root
        (p/'done.txt').write_text('PASS sampled all phases')
        (p/'run.log').write_text('nativeSpeed=x5 multiplier=5 ticks=1 renderSkip=False expectedStep=0.10\n'
            'end town frames=3 seconds=0.050 fps=60 sim=0.3 cameraFrames=3 minimum=1000000\n')
        (p/'inputs.json').write_text(json.dumps(dict(speed=5,minPopulation=1000000,requireLod=1,phases=1)))
        def write(mid=.10,civ=1000000):
            head='t,ms,sim,frame,gc,civ,walkers,update,simulation,units,buildings,cities,visibleCost,render,cameraFrame,cameraMs,readyFrame,readyMs'
            lines=[f'{i/60},16.66667,{mid if i==2 else .1},{i},0,{civ if i==2 else 1000001},700,8,6,1,1,1,1,1,{i-1},16.66667,{i-1},16.66667'
                   for i in range(1,4)]
            (p/'town.csv').write_text('\n'.join([head]+lines))
        write()
        self.assertAlmostEqual(report(p)['town']['simSeconds'],.3)
        for mid,civ in ((.02,1000000),(.10,999999),(.10,-1)):
            write(mid,civ)
            with self.assertRaises(ValueError):
                report(p)
        write()
        (p/'run.log').write_text((p/'run.log').read_text().replace('renderSkip=False','renderSkip=True'))
        with self.assertRaises(ValueError):
            report(p)

    def test_full_trace_contract(self):
        from frames import report
        root=self.root
        (root/'done.txt').write_text('PASS sampled all phases')
        log='nativeSpeed=x5 multiplier=5 ticks=1 renderSkip=False expectedStep=0.10\n'+\
            'start circuit frame=307 zoom=42 cap=-1 pacingHz=60 population=1000123\n'+\
            'end circuit frames=120 seconds=2.150 fps=55.81 sim=12 cameraSeconds=2.150000 readySeconds=2.150000 cameraFrames=120 minimum=1000001\n'
        config=dict(speed=5,minPopulation=1000000,requireLod=1,phases=1,seconds=2,
                    traceVersion=2,circuit=True,extra='ledger',cap=60)
        head='t,ms,sim,frame,gc,civ,walkers,update,simulation,units,buildings,cities,visibleCost,render,cameraFrame,cameraMs,readyFrame,readyMs'
        def write(bad_at=0,ready=0,civ=1000001,dropped=False):
            rows=[head]
            for i in range(1,121):
                prev=306+i
                if dropped and i==80:continue
                t=i/60+(.15 if i>=60 else 0)
                ms=1000/60+(150 if i==60 else 0)
                moment=ready if bad_at==i else ms
                rows.append(f'{t:.5f},{ms:.5f},.1,{prev+1},{int(i==60)},{civ if i==75 else 1000123},400,8,6,1,1,1,1,1,{prev},{ms:.5f},{prev},{moment:.5f}')
            (root/'circuit.csv').write_text('\n'.join(rows))
        def rejected():
            with self.assertRaises(ValueError):
                report(root)
        (root/'run.log').write_text(log)
        (root/'inputs.json').write_text(json.dumps(config))
        write()
        rejected()  # PASS before a confirmed process exit
        for status in ('','-1073741819','0\n1'):
            (root/'exit.txt').write_text(status)
            rejected()
        (root/'exit.txt').write_text('0\n')
        d=report(root)['circuit']
        self.assertEqual(d['readyOver100'],1)
        self.assertEqual(d['readyOver33NearGc'],1)
        self.assertLess(d['readyWorstRolling60fps'],53)
        self.assertEqual(d['readyUnder50fpsFrames'],1)
        self.assertEqual(d['populationChecks'],120)
        self.assertAlmostEqual(d['readyWorldSecondsPerSecond'],12/2.15,places=3)
        for kwargs in (dict(bad_at=60,ready=16.66667),dict(civ=999999),dict(civ=float('inf')),
                       dict(dropped=True),dict(bad_at=50,ready=float('nan'))):
            write(**kwargs)
            rejected()
        write()
        for key,value in (('seconds',3),('circuit',False)):
            (root/'inputs.json').write_text(json.dumps(dict(config,**{key:value})))
            rejected()
        (root/'inputs.json').write_text(json.dumps(config))
        for a,b in (('frame=307','frame=308'),('cameraFrames=120','cameraFrames=119'),
                    ('seconds=2.150','seconds=2.005'),('sim=12','sim=15'),
                    ('minimum=1000001','minimum=1000123'),('pacingHz=60','pacingHz=0')):
            (root/'run.log').write_text(log.replace(a,b))
            rejected()
        (root/'run.log').write_text(log)
        self.assertAlmostEqual(report(root)['circuit']['readyFps'],55.814,places=3)
        # Vanilla world population also counts boats. Verify an independent
        # lower bound from registered living people alone on every frame.
        v3=dict(config,traceVersion=3,minResidents=1000000)
        (root/'inputs.json').write_text(json.dumps(v3))
        rejected()
        base=(root/'circuit.csv').read_text().splitlines()
        for x in ('999999','-1','1000002','nan','1000000.5','inf'):
            test=[base[0]+',residents']+[line+','+(x if i==75 else '1000000')
                                          for i,line in enumerate(base[1:],1)]
            (root/'circuit.csv').write_text('\n'.join(test))
            rejected()
        (root/'circuit.csv').write_text('\n'.join([base[0]+',residents']+
            [line+',1000000' for line in base[1:]]))
        row=report(root)['circuit']
        self.assertEqual(row['minResidents'],1000000)
        self.assertEqual(row['residentChecks'],120)
        # Close-only circuits may never enter the native overhead view.
        (root/'inputs.json').write_text(json.dumps(dict(v3,closeOnly=True)))
        rejected()  # no per-frame zoom field
        valid=(root/'circuit.csv').read_text().splitlines()
        for bad in ['0','nan','0.5','2']:
            rows=[valid[0]+',gameplay']+[line+','+(bad if i==56 else '1') for i,line in enumerate(valid[1:])]
            (root/'circuit.csv').write_text('\n'.join(rows))
            rejected()
        rows=[valid[0]+',gameplay']+[line+',1' for line in valid[1:]]
        (root/'circuit.csv').write_text('\n'.join(rows))
        self.assertEqual(report(root)['circuit']['detailFrames'],120)
        # Normal circuits show all zoom levels and retain all 120 samples.
        (root/'inputs.json').write_text(json.dumps(v3))
        rows[45]=rows[45][:-1]+'0'
        (root/'circuit.csv').write_text('\n'.join(rows))
        zoomed=report(root)['circuit']
        self.assertEqual((zoomed['detailFrames'],zoomed['frames']),(119,120))

    def test_truncated_archive_is_rejected(self):
        self.file.write_bytes(self.file.read_bytes()[:-2])
        with self.assertRaises(ValueError):
            check(self.root,2)

    def test_plain_autosave_with_escaped_strings_across_buffers(self):
        self.data['actors_data'][0]['name']='江南\\山"海'*90000
        directory=self.root/'plain'
        directory.mkdir()
        file=put(directory,self.data,True)
        recovered=[]
        scan(file,recovered.append)
        self.assertEqual(recovered,self.data['actors_data'])
        self.assertTrue(check(directory,2)['ok'])


if __name__=='__main__':
    unittest.main()
