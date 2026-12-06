# -*- coding: utf-8 -*-
"""Inventory public/internal declarations missing XML doc comments."""
import os, re, json, io, sys

ROOT = r'<项目根>\源码'
OUT = r'<项目根>\工具\注释工具\scan.json'
MOD = re.compile(r'^(\s*)(public|internal|protected\s+internal|protected)\s+(.*)$')
ATTR = re.compile(r'^\s*\[')
PRE = re.compile(r'^\s*#')

def scan_file(path):
    with io.open(path, 'r', encoding='utf-8-sig', newline='') as f:
        text = f.read()
    # normalize? keep line endings for writes later; for scanning splitlines
    lines = text.splitlines()
    items = []
    i = 0
    n = len(lines)
    while i < n:
        line = lines[i]
        m = MOD.match(line)
        if not m:
            i += 1
            continue
        stripped = line.strip()
        # exclude modifier-only continuation weirdness
        indent = m.group(1)
        start = i
        # accumulate declaration
        decl_lines = [line]
        paren = line.count('(') - line.count(')')
        bracket = line.count('[') - line.count(']')
        term = None
        j = i
        while j < n:
            cur = lines[j]
            # crude strip of // comments for terminator detection
            code = re.sub(r'//.*$', '', cur)
            if j > i:
                decl_lines.append(cur)
            if j > i:
                paren += cur.count('(') - cur.count(')')
                bracket += cur.count('[') - cur.count(']')
            # terminator (single-line property/type ends with })
            if paren <= 0 and bracket <= 0:
                if re.search(r'[;{}]\s*(//.*)?$', code) or re.search(r'=>\s*$', code) or re.search(r'=>\s*\S', code):
                    term = j
                    break
            j += 1
        if term is None:
            i += 1
            continue
        decl = ' '.join(x.strip() for x in decl_lines)
        # strip attributes that are inline at start of declaration? none
        # determine kind
        k = 'field'
        head = decl.split('{')[0]
        sig = head.split('=')[0]
        mtype = re.search(r'(?<!:)\b(class|struct|interface|enum|record)\s+[A-Za-z_@]', head)
        if mtype:
            k = mtype.group(1)
        elif re.search(r'\bdelegate\b', decl):
            k = 'delegate'
        elif re.search(r'\bevent\b', decl.split('{')[0]):
            k = 'event'
        elif '=>' in head:
            k = 'method' if '(' in sig else 'property'
        elif '(' in sig:
            k = 'method'
        elif re.search(r'\{\s*(get|set|init|add|remove)\b', decl) or re.search(r'\{\s*$', decl):
            k = 'property'
        # doc check upward
        doc = False
        q = start - 1
        while q >= 0:
            s = lines[q].strip()
            if s == '' or PRE.match(lines[q]) or (s.startswith('[') and (s.endswith(']') or s.endswith(')]'))):
                q -= 1
                continue
            if s.startswith('///'):
                doc = True
            break
        if doc:
            i = term + 1
            continue
        # body preview
        body = []
        # find opening brace after term declaration
        bstart = None
        if term < n and '{' in re.sub(r'//.*$', '', lines[term]) and not re.search(r';\s*(//.*)?$', re.sub(r'//.*$', '', lines[term])):
            bstart = term
        else:
            for q2 in range(term + 1, min(term + 4, n)):
                if '{' in re.sub(r'//.*$', '', lines[q2]):
                    bstart = q2
                    break
        if bstart is not None:
            depth = 0
            got = False
            for q2 in range(bstart, min(bstart + 60, n)):
                body.append(lines[q2].strip())
                codeline = re.sub(r'//.*$', '', lines[q2])
                depth += codeline.count('{') - codeline.count('}')
                if depth <= 0 and '{' in ''.join(body):
                    got = True
                    break
                if len(body) >= 25 and q2 > bstart + 12:
                    break
        items.append({
            'line': start + 1,
            'indent': indent,
            'decl': decl,
            'kind': k,
            'attr_line': start + 1,
            'body': body,
            'prev': [x.strip() for x in lines[max(0, start - 3):start] if x.strip()],
        })
        i = term + 1
    return items, len(lines)

def main():
    result = []
    total = 0
    for top in ('navalsuite', 'nasfoundation'):
        base = os.path.join(ROOT, top)
        for dp, dn, fn in os.walk(base):
            dn[:] = [d for d in dn if d not in ('out', 'obj', '.git')]
            for f in sorted(fn):
                if not f.lower().endswith('.cs'):
                    continue
                p = os.path.join(dp, f)
                items, nlines = scan_file(p)
                total += len(items)
                rel = os.path.relpath(p, ROOT)
                result.append({'file': rel, 'path': p, 'lines': nlines, 'missing': items})
    result.sort(key=lambda r: (-len(r['missing']), r['file']))
    with io.open(OUT, 'w', encoding='utf-8') as f:
        json.dump(result, f, ensure_ascii=False, indent=1)
    print('files=%d missing=%d' % (len(result), total))
    for r in result[:30]:
        print('%4d  %s' % (len(r['missing']), r['file']))

if __name__ == '__main__':
    main()
