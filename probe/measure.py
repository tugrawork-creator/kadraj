"""How well, how fast and how exactly whisper.cpp writes down real speech (FLEURS, CC BY 4.0). Runs on GitHub's machines only.
measure.py <folder of whisper-cli> <model.bin> <vad.bin> <fleurs folder> <tr|en> <out folder>"""
import csv, json, math, pathlib, random, re, subprocess, sys, time, wave
import numpy as np
cli, model, vad, data, lang, out = pathlib.Path(sys.argv[1]), sys.argv[2], sys.argv[3], pathlib.Path(sys.argv[4]), sys.argv[5], pathlib.Path(sys.argv[6])
out.mkdir(parents=True, exist_ok=True); slow = '-large-v3-q' in sys.argv[7] or 'medium' in sys.argv[7]; RATE = 16000; rng = np.random.default_rng(7)

def read(p):
    with wave.open(str(p)) as w:
        assert w.getframerate() == RATE and w.getnchannels() == 1, p
        raw = w.readframes(w.getnframes()); n = w.getsampwidth()
    return np.frombuffer(raw, np.int16).astype(np.float32) / 32768 if n == 2 else np.frombuffer(raw, np.float32).copy()

def write(p, x):
    with wave.open(str(p), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE); w.writeframes((np.clip(x, -1, 1) * 32767).astype(np.int16).tobytes())

def words(t):
    if lang == 'tr': t = t.replace('İ', 'i').replace('I', 'ı')
    t = t.lower().replace('\u0307', '').replace('â', 'a').replace('î', 'i').replace('û', 'u')
    t = re.sub(r"['’`]", '' , t)
    return re.sub(r'[^\w\s]', ' ', t).split()

def errors(a, b):
    d = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        last, d[0] = d[0], i
        for j, y in enumerate(b, 1):
            last, d[j] = d[j], min(d[j] + 1, d[j - 1] + 1, last + (x != y))
    return d[-1]

rows = [r for r in csv.reader(open(next(data.rglob('dev.tsv')), encoding='utf-8'), delimiter='\t', quoting=csv.QUOTE_NONE)]
files = {p.name: p for p in data.rglob('*.wav')}
seen, chosen = set(), []
for r in rows:
    if r[0] in seen or r[1] not in files or re.search(r'\d', r[2]): continue
    seen.add(r[0]); chosen.append(r)
random.Random(3).shuffle(chosen); chosen = chosen[:26]
gap = np.zeros(int(RATE * 0.8), np.float32); parts, text, onsets, at = [gap], [], [], len(gap)
for r in chosen:
    x = read(files[r[1]]); x = x / max(1e-4, float(np.sqrt(np.mean(x ** 2)))) * 0.08
    e = np.sqrt(np.convolve(x ** 2, np.ones(320) / 320, 'same')); loud = np.nonzero(e > 0.02)[0]
    onsets.append((at + (loud[0] if len(loud) else 0)) / RATE); text += words(r[2]); parts += [x, gap]; at += len(x) + len(gap)
clean = np.concatenate(parts); seconds = len(clean) / RATE

def game(n):
    """Something like a game: rumble, music and shots, all made here."""
    t = np.arange(n) / RATE; white = rng.standard_normal(n).astype(np.float32)
    low = np.convolve(white, np.ones(40) / 40, 'same') * 4
    tune = sum(np.sin(2 * math.pi * f * t) * (0.5 + 0.5 * np.sin(2 * math.pi * t / (3 + i))) for i, f in enumerate((110, 165, 220, 330, 440)))
    x = low + 0.35 * tune.astype(np.float32)
    for s in rng.integers(0, max(1, n - 6000), n // 12000):
        x[s:s + 6000] += rng.standard_normal(6000).astype(np.float32) * np.exp(-np.arange(6000) / 900).astype(np.float32) * 5
    return x / float(np.sqrt(np.mean(x ** 2)))

level = float(np.sqrt(np.mean(clean ** 2)))
sounds = {'temiz': clean, 'oyun10dB': clean + game(len(clean)) * level / 10 ** (10 / 20), 'oyun3dB': clean + game(len(clean)) * level / 10 ** (3 / 20)}
sounds['yalniz-oyun'] = game(RATE * 90) * 0.05; sounds['sessizlik'] = rng.standard_normal(RATE * 90).astype(np.float32) * 0.0005
result = []
for name, x in sounds.items():
    write(out / f'{name}.wav', x)
    for v in ([], ['--vad', '-vm', vad]):
        if name == 'oyun3dB' and not v: continue
        # The largest one is only the measure for the others, and very slow here.
        if slow and (name, bool(v)) not in (('temiz', False), ('oyun10dB', True)): continue
        base = out / f'{name}{"-vad" if v else ""}'
        t0 = time.time()
        p = subprocess.run([str(next(cli.rglob('whisper-cli.exe'))), '-m', model, '-l', lang, '-t', '4', '-ojf', '-of', str(base), '-f', str(out / f'{name}.wav')] + v, capture_output=True)
        took = time.time() - t0
        row = dict(sound=name, vad=bool(v), took=round(took, 1), speed=round(len(x) / RATE / took, 2), exit=p.returncode)
        try: d = json.loads(pathlib.Path(str(base) + '.json').read_text(encoding='utf-8', errors='replace'))
        except Exception as e: row['problem'] = (p.stderr[-600:] or b'').decode(errors='replace') + repr(e); result.append(row); print(row, flush=True); continue
        said = ''.join(s['text'] for s in d['transcription']); got = words(said); row['words'] = len(got)
        if name in ('yalniz-oyun', 'sessizlik'): row['text'] = said[:200]
        else:
            row['wer'] = round(errors(text, got) / len(text) * 100, 1)
            starts, now = [], None
            for s in d['transcription']:
                for k in s.get('tokens', []):
                    if k['text'].startswith('[_'): continue
                    if k['text'].startswith(' ') or now is None: starts.append(k['offsets']['from'] / 1000)
                    now = k
            off = [min(((abs(s - o), s - o) for s in starts), default=(9, 9))[1] for o in onsets]
            row['onset_median_ms'] = round(float(np.median(np.abs(off))) * 1000); row['onset_90_ms'] = round(float(np.percentile(np.abs(off), 90)) * 1000)
        result.append(row); print(json.dumps(row, ensure_ascii=False), flush=True)
        if name == 'temiz' and not v: (out / 'gercek.txt').write_text(' '.join(text), encoding='utf-8'); (out / 'yazilan.txt').write_text(' '.join(got), encoding='utf-8')
        m = re.search(r'(?:peak|Peak).*', p.stderr.decode(errors='replace'))
json.dump(dict(model=pathlib.Path(model).name, mb=round(pathlib.Path(model).stat().st_size / 1e6), lang=lang, seconds=round(seconds), reference=len(text), rows=result), open(out / 'sonuc.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
for w in out.glob('*.wav'): w.unlink()
