# -*- coding: utf-8 -*-
import io
p = r'<项目根>\工具\注释工具\map_nasfoundation.txt'
t = io.open(p, encoding='utf-8-sig').read()
head, rest = t.split('@@ nasfoundation\\launcher\\NaSLauncher.cs', 1)
lines = head.splitlines(True)
out = []
removed = False
for ln in lines:
    if not removed and ln.strip() == '服务注册表。':
        removed = True
        continue
    out.append(ln)
t2 = ''.join(out) + '@@ nasfoundation\\launcher\\NaSLauncher.cs' + rest
io.open(p, 'w', encoding='utf-8-sig', newline='').write(t2)
print('removed', removed)
