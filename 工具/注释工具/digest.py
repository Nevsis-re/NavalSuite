# -*- coding: utf-8 -*-
import json, io, sys, os

SCAN = r'<项目根>\工具\注释工具\scan.json'
OUTDIR = r'<项目根>\工具\注释工具\digest'

GROUPS = {
 'core': ['navalsuite\\Core\\', 'navalsuite\\Modules\\Data\\', 'navalsuite\\Modules\\Ui\\'],
 'radar': ['navalsuite\\Modules\\Radar\\'],
 'weapons': ['navalsuite\\Modules\\Weapons\\', 'navalsuite\\Modules\\Missiles\\'],
 'air': ['navalsuite\\Modules\\AirPlus\\'],
 'builder': ['navalsuite\\Modules\\Builder\\'],
 'perf': ['navalsuite\\Modules\\Perf\\'],
 'tactics': ['navalsuite\\Modules\\Tactics\\', 'navalsuite\\Modules\\Wingman\\'],
 'bootstrap': ['navalsuite\\Bootstrap\\'],
 'nasfoundation': ['nasfoundation\\'],
 'legacy': ['navalsuite\\_legacy\\', 'navalsuite\\tests\\', 'navalsuite\\tools\\'],
}

def main(group, maxbody=14):
    d = json.load(io.open(SCAN, encoding='utf-8'))
    prefixes = GROUPS[group]
    rows = [r for r in d if any(r['file'].startswith(p) for p in prefixes)]
    os.makedirs(OUTDIR, exist_ok=True)
    path = os.path.join(OUTDIR, group + '.txt')
    total = 0
    with io.open(path, 'w', encoding='utf-8') as f:
        for r in rows:
            if not r['missing']:
                continue
            f.write(u'\n### %s  (%d missing, %d lines)\n' % (r['file'], len(r['missing']), r['lines']))
            for it in r['missing']:
                total += 1
                f.write(u'--L%d [%s] %s\n' % (it['line'], it['kind'], it['decl'][:220]))
                if it['prev']:
                    f.write(u'   prev: %s\n' % u' | '.join(it['prev'][-2:]))
                if it['body']:
                    b = it['body'][:maxbody]
                    f.write(u'   body: %s\n' % u' \\n '.join(b))
    print('%s: %d entries, %d chars -> %s' % (group, total, os.path.getsize(path), path))

if __name__ == '__main__':
    main(sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 14)
