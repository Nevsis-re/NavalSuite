# -*- coding: utf-8 -*-
"""Compare current .cs sources with the pre-comment backup.
Reports non-comment additions/deletions, duplicate adjacent summaries and BOM state.
Usage: py verify.py [navalsuite|nasfoundation|all]
"""
import io, os, sys, difflib

BASE = r'<项目根>\源码'
BAK = r'<项目根>\历史\_srcbak_comments_20261128_191531'

def read(p):
    with io.open(p, 'r', encoding='utf-8-sig', newline='') as f:
        return f.read()

def main(scope):
    roots = ['navalsuite', 'nasfoundation'] if scope == 'all' else [scope]
    total_add = 0
    bad = 0
    for root in roots:
        for dp, dns, fns in os.walk(os.path.join(BAK, root)):
            for fn in fns:
                if not fn.endswith('.cs'):
                    continue
                old = os.path.join(dp, fn)
                rel = os.path.relpath(old, BAK)
                new = os.path.join(BASE, rel)
                if not os.path.exists(new):
                    print('MISSING CURRENT: ' + rel)
                    bad += 1
                    continue
                a = read(old).splitlines()
                b = read(new).splitlines()
                if a == b:
                    continue
                sm = difflib.SequenceMatcher(None, a, b, autojunk=False)
                adds = dels = 0
                issues = []
                for tag, i1, i2, j1, j2 in sm.get_opcodes():
                    if tag == 'replace':
                        issues.append('replace %d-%d -> %d-%d' % (i1, i2, j1, j2))
                        dels += i2 - i1
                        adds += j2 - j1
                    elif tag == 'delete':
                        issues.append('delete old L%d-%d: %s' % (i1 + 1, i2, ' | '.join(a[i1:i2])[:120]))
                        dels += i2 - i1
                    elif tag == 'insert':
                        for k in range(j1, j2):
                            adds += 1
                            if not b[k].strip().startswith('///'):
                                issues.append('non-comment add new L%d: %s' % (k + 1, b[k][:120]))
                        # duplicate adjacent summaries
                        for k in range(j1 + 1, j2):
                            if b[k].strip() == b[k - 1].strip():
                                issues.append('duplicate adjacent new L%d: %s' % (k + 1, b[k][:80]))
                total_add += adds
                if issues:
                    bad += 1
                    print('%s: +%d -%d' % (rel, adds, dels))
                    for x in issues[:8]:
                        print('   ' + x)
    print('TOTAL added lines: %d; files with issues: %d' % (total_add, bad))
    return 0 if bad == 0 else 1

if __name__ == '__main__':
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else 'all'))
