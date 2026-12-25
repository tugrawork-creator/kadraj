"""A small English model of the same family, and how loud the sound should be for the Turkish one."""
import os, shutil, subprocess, sys, tarfile, zipfile, urllib.request
import numpy as np, onnx
sys.path.insert(0, 'probe'); sys.path.insert(0, 'probe/ml')
from measure2 import fleurs, pad, pairs, words, get
from eskit import older
what = sys.argv[1]
def score(clips, texts, lang):
    w = n = 0
    for (_, ref), t in zip(clips, texts): a = words(ref, lang); w += pairs(a, words(t, lang))[0]; n += len(a)
    return 100 * w / n
def run(model, sounds, name):
    shutil.rmtree(name, ignore_errors=True); os.makedirs(name)
    for i, x in enumerate(sounds): np.asarray(x, np.float32).tofile(f'{name}/{i:03d}.f32')
    r = subprocess.run(['Dene.exe', model, name, f'{name}.txt'], capture_output=True, text=True, encoding='utf-8', errors='replace'); print('  ', r.returncode, r.stdout.strip()[-900:].replace('\n', ' | '), flush=True)
    return None if r.returncode else [l.rstrip('\n').split('\t')[1] for l in open(f'{name}.txt', encoding='utf-8')]
if what == 'en':
    n = 'sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8'; urllib.request.urlretrieve(f'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/{n}.tar.bz2', 'en.tar.bz2')
    print('archive', os.path.getsize('en.tar.bz2'))
    with tarfile.open('en.tar.bz2') as t: t.extractall('asil-en', filter='data')
    d = f'asil-en/{n}'; print(os.listdir(d)); os.makedirs('yeni-en', exist_ok=True)
    for k in ('encoder', 'decoder', 'joiner'):
        f = next(f'{d}/{x}' for x in os.listdir(d) if x.startswith(k) and x.endswith('.onnx')); m = onnx.load(f)
        print(k, os.path.getsize(f), [(i.name, [v.dim_value or v.dim_param for v in i.type.tensor_type.shape.dim]) for i in m.graph.input], [o.name for o in m.graph.output])
        if k == 'encoder': print({p.key: p.value for p in m.metadata_props})
        older(f, f'yeni-en/{k}.onnx')
    shutil.copy(d + '/tokens.txt', 'yeni-en/tokens.txt'); print('tokens', sum(1 for _ in open('yeni-en/tokens.txt', encoding='utf-8')))
    with zipfile.ZipFile('model.zip', 'w', zipfile.ZIP_DEFLATED) as z:
        for f in os.listdir('yeni-en'): z.write('yeni-en/' + f, f)
    print('packed', os.path.getsize('model.zip'))
    clips = fleurs('en', 60)
    for db in (-26, -14):
        s = [pad(x * 10 ** (db / 20) / max(1e-6, np.sqrt(np.mean(x ** 2)))) for x, _ in clips]; t = run('yeni-en', s, f'en{-db}')
        if t: print(f'English at {db} dB: wrong words %.1f %%' % score(clips, t, 'en')); [print('   ', x) for x in t[:3]]
else:
    REPO = 'ufakai/ufakzeka-kulak/resolve/886194bb06f71460169cd741e1fd8ed515fd9d1c/sherpa-onnx-tdt'; os.makedirs('yeni', exist_ok=True)
    for k in ('encoder', 'decoder', 'joiner'): older(str(get(f'{REPO}/{k}.int8.onnx', f'model/{k}.int8.onnx')), f'yeni/{k}.onnx')
    shutil.copy(str(get(f'{REPO}/tokens.txt', 'model/tokens.txt')), 'yeni/tokens.txt'); open('model.zip', 'wb').close()
    clips = fleurs('tr', 60); rms = lambda x: max(1e-6, np.sqrt(np.mean(x ** 2)))
    for db in (-38, -26, -20, -14, -8, -2):
        t = run('yeni', [pad(x * 10 ** (db / 20) / rms(x)) for x, _ in clips], f'tr{-db}')
        if t: print(f'Turkish at {db} dB: wrong words %.1f %%' % score(clips, t, 'tr'), flush=True)
    # Pieces of a long recording: several people one behind the other, as long as a piece may be.
    for most in (12, 20, 28):
        groups, sounds, now, refs = [], [], [], []
        for x, ref in clips:
            x = x * 10 ** (-14 / 20) / rms(x)
            if now and sum(map(len, now)) + len(x) > most * 16000: sounds.append(pad(np.concatenate(now))); groups.append((None, ' '.join(refs))); now, refs = [], []
            now += [x, np.zeros(4800, np.float32)]; refs.append(ref)
        sounds.append(pad(np.concatenate(now))); groups.append((None, ' '.join(refs))); t = run('yeni', sounds, f'uzun{most}')
        if t: print(f'Turkish in pieces of {most} s ({len(sounds)}): wrong words %.1f %%' % score(groups, t, 'tr'), flush=True)
