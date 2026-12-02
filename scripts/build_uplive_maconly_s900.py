# 記錄用建置腳本（原機器絕對路徑）
# 重新執行前請依實際環境調整 BASE / BT / APKTOOL / dest。
# 腳本內的 D:\Rom 是歷史輸出路徑；目前成功包放在 D:\UPLive。

import os, subprocess, shutil
from pathlib import Path

base = Path(r'C:\Users\JS\AppData\Local\Temp\opencode\apkfix')
src = base / 'uplive_maconly_0027457BCDA2'
tree = base / 'uplive_maconly_s900'
if tree.exists():
    shutil.rmtree(tree)
shutil.copytree(src, tree)
build_dir = tree / 'build'
if build_dir.exists():
    shutil.rmtree(build_dir)

appctx = tree / 'smali' / 'com' / 'liveplayer' / 'tv' / 'AppContext.smali'
s = appctx.read_text(encoding='utf-8')
old = '    const-string v0, "X12"'
new = '    const-string v0, "S900"'
assert s.count(old) == 2, s.count(old)
appctx.write_text(s.replace(old, new), encoding='utf-8')
print('model/model2 = S900')

bt = r'C:\Users\JS\AppData\Local\Android\Sdk\build-tools\35.0.1'
unsigned = str(base / 'uplive-maconly-s900-unsigned.apk')
aligned = str(base / 'uplive-maconly-s900-aligned.apk')
final = str(base / 'uplive-maconly-s900.apk')
dest = r'D:\Rom\UPLive_MAConly_S900_0027457BCDA2.apk'

subprocess.run([r'C:\Users\JS\scoop\shims\apktool.bat', 'b', str(tree), '-o', unsigned], cwd=str(base), check=True)
subprocess.run([os.path.join(bt, 'zipalign.exe'), '-f', '-p', '4', unsigned, aligned], check=True)
shutil.copyfile(aligned, final)
subprocess.run([os.path.join(bt, 'apksigner.bat'), 'sign',
                '--ks', os.path.join(os.environ['USERPROFILE'], '.android', 'debug.keystore'),
                '--ks-pass', 'pass:android', '--key-pass', 'pass:android',
                '--ks-key-alias', 'androiddebugkey', final], check=True)
shutil.copyfile(final, dest)
print(dest, os.path.getsize(dest))
