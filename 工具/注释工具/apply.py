# -*- coding: utf-8 -*-
"""Apply /// summaries to source files. Mapping format:
@@ relative\path.cs
comment for 1st missing decl
comment for 2nd missing decl
...
Empty lines and lines starting with '##' are ignored.
"""
import io, os, re, sys, json

ROOT = r'<项目根>\源码'
SCAN = r'<项目根>\工具\注释工具\scan.json'
MOD = re.compile(r'^\s*(public|internal|protected\s+internal|protected)\s')

def esc(s):
    return s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')

def load_mapping(path):
    groups = []
    cur = None
    with io.open(path, encoding='utf-8-sig') as f:
        for raw in f:
            line = raw.rstrip('\r\n')
            if line.startswith('@@ '):
                cur = (line[3:].strip(), [])
                groups.append(cur)
            elif line.strip() == '' or line.startswith('##'):
                continue
            else:
                if cur is None:
                    raise RuntimeError('comment before @@ header: ' + line)
                cur[1].append(line.strip())
    return groups

def main(mapfile):
    scan = {r['file']: r for r in json.load(io.open(SCAN, encoding='utf-8'))}
    errs = []
    total = 0
    for rel, texts in load_mapping(mapfile):
        rel = rel.replace('/', '\\')
        if rel not in scan:
            errs.append('unknown file: ' + rel); continue
        exp = scan[rel]['missing']
        if len(texts) != len(exp):
            errs.append('%s: mapping %d != missing %d' % (rel, len(texts), len(exp)))
            continue
        path = os.path.join(ROOT, rel)
        with io.open(path, 'r', encoding='utf-8-sig', newline='') as f:
            text = f.read()
        nl = '\r\n' if '\r\n' in text else '\n'
        lines = text.splitlines(True)
        for idx in range(len(exp) - 1, -1, -1):
            e = exp[idx]
            d = e['line'] - 1
            if d < 0 or d >= len(lines) or not MOD.match(lines[d]):
                errs.append('%s L%d: declaration moved/missing' % (rel, e['line'])); continue
            ins = d
            q = d - 1
            while q >= 0:
                s = lines[q].strip()
                if s.startswith('['):
                    ins = q
                    q -= 1
                    if ']' not in s:
                        while q >= 0 and not lines[q].strip().startswith('['):
                            ins = q
                            q -= 1
                    continue
                break
            # already documented directly above (e.g. attribute docs)
            if ins - 1 >= 0 and lines[ins - 1].strip().startswith('///'):
                errs.append('%s L%d: already documented' % (rel, e['line'])); continue
            indent = lines[ins][:len(lines[ins]) - len(lines[ins].lstrip())]
            lines.insert(ins, indent + '/// <summary>' + esc(texts[idx]) + '</summary>' + nl)
            total += 1
        with io.open(path, 'w', encoding='utf-8-sig', newline='') as f:
            f.write(''.join(lines))
        print('%s: +%d' % (rel, len(exp)))
    if errs:
        print('\nERRORS:')
        for x in errs:
            print(' ', x)
        sys.exit(1)
    print('inserted=%d' % total)

if __name__ == '__main__':
    main(sys.argv[1])
