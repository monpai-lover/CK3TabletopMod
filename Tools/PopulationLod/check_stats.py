"""Inspect two CK3Bench statistics snapshots from the same frame."""
import json
import sqlite3
import sys
from pathlib import Path

def check(d):
    names = ["stats-standard", "stats-shared"]
    paths = [d / folder / "map_stats.s3db" for folder in names]
    if not all(p.is_file() for p in paths):
        raise ValueError("Missing statistics")
    c = sqlite3.connect("file::memory:", uri=True)
    try:
        schemas = []
        for p, alias in zip(paths, ["a", "b"]):
            c.execute("attach database ? as "+alias,(p.resolve().as_uri()+"?mode=ro&immutable=1",))
            integrity = list(c.execute(f"pragma {alias}.integrity_check"))
            if integrity != [("ok",)]: raise ValueError(str(integrity[:5]))
            schemas.append(sorted(c.execute(f"select type,name,tbl_name,sql from {alias}.sqlite_master")))
        if schemas[0]!=schemas[1]: raise ValueError("Schema mismatch")
        rows={}
        for kind, name, _, _ in schemas[0]:
            if kind!="table":continue
            table = '"'+name.replace('"','""')+'"'
            left, right = (c.execute(f"select * from {alias}.{table}") for alias in ["a","b"])
            from collections import Counter
            x,y = Counter(left),Counter(right)
            if x!=y: raise ValueError("Rows mismatch: "+name)
            rows[name]=sum(x.values())
        return {"integrity_check":"ok","tables":len(rows),"row_count":sum(rows.values()),"counts":rows,"bytes":[p.stat().st_size for p in paths]}
    finally:c.close()

if __name__ == "__main__":
    d=Path(sys.argv[1])
    outcome=check(d)
    (d/"stats-equality.json").write_text(json.dumps(outcome,ensure_ascii=False,indent=2),encoding="utf-8")
    del outcome["counts"]
    print(json.dumps(outcome))

