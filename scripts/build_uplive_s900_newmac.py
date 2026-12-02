# 記錄用建置腳本（原機器絕對路徑）
# 重新執行前請依實際環境調整 BASE / BT / APKTOOL / dest。
# 腳本內的 D:\Rom 是歷史輸出路徑；目前成功包放在 D:\UPLive。

import os, subprocess, shutil
from pathlib import Path

base = Path(r'C:\Users\JS\AppData\Local\Temp\opencode\apkfix')
src = base / 'uplive_maconly_s900'
tree = base / 'uplive_s900_00274578CDB3'
if tree.exists():
    shutil.rmtree(tree)
shutil.copytree(src, tree)
build_dir = tree / 'build'
if build_dir.exists():
    shutil.rmtree(build_dir)

dev = tree / 'smali' / 'com' / 'liveplayer' / 'tv' / 'utils' / 'DeviceConfiguration.smali'
s = dev.read_text(encoding='utf-8')
pairs = [
    ('0027457BCDA2', '00274578CDB3'),
    ('00:27:45:7B:CD:B2', '00:27:45:78:CD:B3'),
]
for old, new in pairs:
    n = s.count(old)
    assert n > 0, old
    s = s.replace(old, new)
    print(old, '->', new, n)
dev.write_text(s, encoding='utf-8')

bt = r'C:\Users\JS\AppData\Local\Android\Sdk\build-tools\35.0.1'
unsigned = str(base / 'uplive-s900-newmac-unsigned.apk')
aligned = str(base / 'uplive-s900-newmac-aligned.apk')
final = str(base / 'uplive-s900-newmac.apk')
dest = r'D:\Rom\UPLive_S900_00274578CDB3.apk'

subprocess.run([r'C:\Users\JS\scoop\shims\apktool.bat', 'b', str(tree), '-o', unsigned], cwd=str(base), check=True)
subprocess.run([os.path.join(bt, 'zipalign.exe'), '-f', '-p', '4', unsigned, aligned], check=True)
shutil.copyfile(aligned, final)
subprocess.run([os.path.join(bt, 'apksigner.bat'), 'sign',
                '--ks', os.path.join(os.environ['USERPROFILE'], '.android', 'debug.keystore'),
                '--ks-pass', 'pass:android', '--key-pass', 'pass:android',
                '--ks-key-alias', 'androiddebugkey', final], check=True)
shutil.copyfile(final, dest)
print(dest, os.path.getsize(dest))
