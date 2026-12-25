"""The recognizer of Windows itself against the program it was made for: same sounds, same model."""
import os, shutil, subprocess, sys, time, zipfile
import numpy as np
sys.path.insert(0, 'probe'); sys.path.insert(0, 'probe/ml')
from measure2 import Sherpa, fleurs, pad, pairs, words, get
from eskit import older
REPO = 'ufakai/ufakzeka-kulak/resolve/886194bb06f71460169cd741e1fd8ed515fd9d1c/sherpa-onnx-tdt'
os.makedirs('yeni', exist_ok=True); os.makedirs('asil', exist_ok=True); os.makedirs('ses', exist_ok=True)
for n in ('encoder', 'decoder', 'joiner'):
    f = str(get(f'{REPO}/{n}.int8.onnx', f'model/{n}.int8.onnx')); shutil.copy(f, f'asil/{n}.onnx'); older(f, f'yeni/{n}.onnx'); print(n, os.path.getsize(f), os.path.getsize(f'yeni/{n}.onnx'))
for d in ('yeni', 'asil'): shutil.copy(str(get(f'{REPO}/tokens.txt', 'model/tokens.txt')), d + '/tokens.txt')
with zipfile.ZipFile('model.zip', 'w', zipfile.ZIP_DEFLATED) as z:
    for n in os.listdir('yeni'): z.write('yeni/' + n, n)
print('packed', os.path.getsize('model.zip'))
import onnxruntime as ort
x = np.random.default_rng(1).standard_normal((1, 80, 300)).astype(np.float32); feed = {'audio_signal': x, 'length': np.array([300], np.int64)}
a, b = (ort.InferenceSession(d + '/encoder.onnx', providers=['CPUExecutionProvider']).run(None, feed)[0] for d in ('asil', 'yeni'))
print('encoder: largest difference', float(np.abs(a - b).max()), 'of', float(np.abs(a).max()), flush=True)
clips = fleurs('tr', 60); sounds = [pad(x) for x, _ in clips]
s = Sherpa('kulak'); out, took, *_ = s.run(sounds, 'tr'); total = sum(len(x) for x in sounds) / 16000; print(f'sherpa {total / took:.1f} times as fast')
for i, x in enumerate(sounds): np.asarray(x * 8, np.float32).tofile(f'ses/{i:03d}.f32')
def count(texts):
    w = n = 0
    for (_, ref), t in zip(clips, texts): a = words(ref, 'tr'); w += pairs(a, words(t, 'tr'))[0]; n += len(a)
    return 100 * w / n
print('wrong words, sherpa: %.1f %%' % count([o[0] for o in out]), flush=True)
for d in ('yeni', 'asil'):
    r = subprocess.run(['Dene.exe', d, 'ses', f'{d}.txt'], capture_output=True, text=True, encoding='utf-8', errors='replace'); print('==', d, r.returncode); print(r.stdout[-1500:])
    if r.returncode: continue
    rows = [l.rstrip('\n').split('\t') for l in open(f'{d}.txt', encoding='utf-8')]
    print('wrong words, Windows: %.1f %%' % count([r[1] for r in rows]), 'same text:', sum(r[1].split() == o[0].split() for r, o in zip(rows, out)), 'of', len(rows))
    off = []
    for r, o in zip(rows, out):
        t = [float(v) for v in r[2].split()]
        if len(t) == len(o[1]): off += [x - y for x, (_, y) in zip(t, o[1])]
    print('times: largest difference %.2f s in %d words' % (max(map(abs, off)), len(off)) if off else 'no times')
    for r, o in list(zip(rows, out))[:4]: print('  W', r[1]); print('  S', o[0])
