"""Which free recognizer writes down Turkish best on an ordinary computer? Runs on GitHub's machines only; made-up game sound.
measure2.py <engine: turbo|small|kulak|qitv> <parts, comma separated> <out.json>
Speech: FLEURS test (CC BY 4.0), Real-TurnTurk (Apache-2.0). Everybody gets the same pieces and is counted the same way."""
import csv, json, math, os, pathlib, random, re, subprocess, sys, tarfile, time, urllib.request, wave
import numpy as np
RATE = 16000
HF = 'https://huggingface.co/'

# ---------- counting ----------
def say(n, lang):
    try:
        from num2words import num2words
        return re.sub(r'[-,]', ' ', num2words(int(n), lang=lang))
    except Exception: return n

def parts_of(number, lang):
    """num2words writes Turkish numbers in one word; people and models separate them."""
    w = say(number, lang)
    if lang != 'tr': return w
    names = 'katrilyon trilyon milyar milyon bin yüz doksan seksen yetmiş altmış elli kırk otuz yirmi on dokuz sekiz yedi altı beş dört üç iki bir sıfır'.split()
    out, w = [], w.replace(' ', '').lower()
    while w:
        for n in names:
            if w.startswith(n): out.append(n); w = w[len(n):]; break
        else: return number
    return ' '.join(out)

def words(t, lang):
    if lang == 'tr': t = t.replace('İ', 'i').replace('I', 'ı')
    t = t.lower().replace('\u0307', '')
    for a, b in (('â', 'a'), ('î', 'i'), ('û', 'u')): t = t.replace(a, b)
    t = re.sub(r"(\d)[.,](?=\d{3}\b)", r'\1', t)
    t = re.sub(r"['’`]", '', t)
    t = re.sub(r'\d+', lambda m: ' ' + parts_of(m.group(), lang) + ' ', t)
    return re.sub(r'[^\w\s]|_', ' ', t).split()

def pairs(a, b):
    """Edit distance with its path: how many errors, and which word of b is which of a."""
    n, m = len(a), len(b); d = np.zeros((n + 1, m + 1), np.int32); d[:, 0] = range(n + 1); d[0] = range(m + 1)
    for i in range(1, n + 1):
        for j in range(1, m + 1): d[i, j] = min(d[i-1, j] + 1, d[i, j-1] + 1, d[i-1, j-1] + (a[i-1] != b[j-1]))
    i, j, same = n, m, {}
    while i and j:
        if d[i, j] == d[i-1, j-1] + (a[i-1] != b[j-1]):
            if a[i-1] == b[j-1]: same[i-1] = j-1
            i, j = i-1, j-1
        elif d[i, j] == d[i-1, j] + 1: i -= 1
        else: j -= 1
    return int(d[n, m]), same

FILL = re.compile(r'^(ı+|ıı+m*|e|ee+|eh+|h[ıi]+h?[ıi]*|hm+|ım+|mm+|aa+|öö+)$')

# ---------- sound ----------
def level(x): return x / max(1e-5, float(np.sqrt(np.mean(x ** 2)))) * 0.08

def edges(x):
    """Where the speaking begins and ends."""
    e = np.sqrt(np.convolve(x ** 2, np.ones(160) / 160, 'same')); top = np.percentile(e, 95); loud = np.nonzero(e > top * 0.08)[0]
    return (int(loud[0]), int(loud[-1])) if len(loud) else (0, len(x) - 1)

def game(n, seed):
    """Something like a game, all made here: rumble, music, shots, clicks."""
    rng = np.random.default_rng(seed); t = np.arange(n) / RATE; white = rng.standard_normal(n).astype(np.float32)
    x = np.convolve(white, np.ones(40) / 40, 'same') * 4
    chord = rng.choice([98, 110, 131, 147]) * np.array([1, 1.5, 2, 3, 4])
    x = x + 0.35 * sum(np.sin(2 * math.pi * f * t) * (0.5 + 0.5 * np.sin(2 * math.pi * t / (1.5 + i))) for i, f in enumerate(chord)).astype(np.float32)
    for s in rng.integers(0, max(1, n - 6000), max(1, n // 9000)):
        x[s:s + 6000] += rng.standard_normal(6000).astype(np.float32) * np.exp(-np.arange(6000) / rng.uniform(300, 1800)).astype(np.float32) * rng.uniform(2, 7)
    return x / float(np.sqrt(np.mean(x ** 2)))

def mix(x, db, seed): return x + game(len(x), seed) * 0.08 / 10 ** (db / 20)

def pad(x, before=0.4, after=0.4):
    q = lambda s: (np.random.default_rng(5).standard_normal(int(RATE * s)) * 0.0003).astype(np.float32)
    return np.concatenate([q(before), x, q(after)])

def get(url, to):
    to = pathlib.Path(to); to.parent.mkdir(parents=True, exist_ok=True)
    if not to.exists():
        for n in range(4):
            try: urllib.request.urlretrieve(HF + url, str(to) + '.part'); os.replace(str(to) + '.part', to); break
            except Exception as e: print('again', url, e, flush=True); time.sleep(10)
    return to

def fleurs(lang, count, split='test'):
    import soundfile as sf, io
    f = {'tr': 'tr_tr', 'en': 'en_us'}[lang]; base = f'datasets/google/fleurs/resolve/70bb2e84b976b7e960aa89f1c648e09c59f894dd/data/{f}/'
    rows = list(csv.reader(open(get(base + split + '.tsv', f'data/{f}.tsv'), encoding='utf-8'), delimiter='\t', quoting=csv.QUOTE_NONE))
    seen, chosen = set(), []
    random.Random(3).shuffle(rows)
    for r in rows:
        if r[0] in seen or re.search(r'\d', r[2]) or not 3 <= int(r[5]) / RATE <= 22: continue
        seen.add(r[0]); chosen.append(r)
        if len(chosen) == count: break
    want = {r[1]: r for r in chosen}; out = {}
    with tarfile.open(get(base + f'audio/{split}.tar.gz', f'data/{f}.tar.gz')) as t:
        for m in t:
            name = pathlib.PurePosixPath(m.name).name
            if name in want:
                x, rate = sf.read(io.BytesIO(t.extractfile(m).read()), dtype='float32'); assert rate == RATE and x.ndim == 1
                a, b = edges(x); out[name] = level(x[max(0, a - 160):b + 160])
                if len(out) == len(want): break
    return [(out[r[1]], r[2]) for r in chosen]

def talk(count):
    """Two people talking freely, each with a microphone of their own: the nearest there is to players on Discord."""
    import av
    rev = 'datasets/tugrulbayrak/Real-TurnTurk/resolve/cfe5a85098654fffe01d5a18f58ffa15bd29913a/'; out = []
    for rec, who in (('rec01', {'p06': 'L', 'p03': 'R'}), ('rec02', {'p04': 'L', 'p06': 'R'})):
        rows = list(csv.DictReader(open(get(rev + f'{rec}/{rec}__text.csv', f'data/{rec}.csv'), encoding='utf-8-sig')))
        s = lambda t: sum(float(v) * k for v, k in zip(t.split(':'), (3600, 60, 1)))
        for p, side in who.items():
            c = av.open(str(get(rev + f'{rec}/{rec}__{side}_{p}.webm', f'data/{rec}{side}.webm'))); r = av.AudioResampler('flt', 'mono', RATE)
            x = np.concatenate([g.to_ndarray().reshape(-1) for f in c.decode(audio=0) for g in r.resample(f)]).astype(np.float32)
            mine = [(s(q['start_time']), s(q['end_time']), q['text']) for q in rows if q['speaker'] == p]; now = None; joined = []
            for a, b, t in mine:
                if now and a - now[1] < 0.25 and b - now[0] < 14: now = (now[0], b, now[2] + ' ' + t)
                else:
                    if now: joined.append(now)
                    now = (a, b, t)
            joined.append(now)
            for a, b, t in joined:
                if len(t.split()) >= 5: out.append((level(x[int(max(0, a - 0.15) * RATE):int((b + 0.15) * RATE)]), t))
    random.Random(4).shuffle(out)
    return out[:count]

# ---------- engines: each gives, for every piece, its text and its words with their beginnings ----------
class Whisper:
    def __init__(s, name):
        s.model = get(f'ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-{name}.bin', f'model/{name}.bin')
        s.preset = 'large.v3.turbo' if 'turbo' in name else 'small'; s.mb = s.model.stat().st_size / 1e6; s.name = 'whisper ' + name
    def run(s, sounds, lang, dtw=True, threads=4):
        import psutil
        d = pathlib.Path('work'); d.mkdir(exist_ok=True); files = []
        for f in d.iterdir(): f.unlink()
        for i, x in enumerate(sounds):
            f = d / f'{i:03}.wav'; files.append(f)
            with wave.open(str(f), 'wb') as w: w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE); w.writeframes((np.clip(x, -1, 1) * 32767).astype(np.int16).tobytes())
        exe = next(pathlib.Path('whisper').rglob('whisper-cli.exe'))
        cmd = [str(exe), '-m', str(s.model), '-l', lang, '-t', str(threads), '-bs', '1', '-bo', '1', '-mc', '0', '-sns', '-ojf'] + (['-nfa', '-dtw', s.preset] if dtw else []) + [str(f) for f in files]
        t0 = time.time(); p = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=open('work.log', 'wb')); q = psutil.Process(p.pid); peak = 0
        while p.poll() is None:
            try: peak = max(peak, q.memory_info().peak_wset)
            except Exception: pass
            time.sleep(0.2)
        took = time.time() - t0; log = open('work.log', encoding='utf-8', errors='replace').read()
        load = sum(float(v) for v in re.findall(r'load time =\s*([\d.]+) ms', log)) / 1000; out = []
        if p.returncode: print('EXIT', p.returncode, log[-900:], flush=True)
        for f in files:
            try: j = json.loads(pathlib.Path(str(f) + '.json').read_bytes().decode('utf-8', 'surrogateescape'))
            except Exception as e: print('no result', f, e, flush=True); out.append(('', [], [])); continue
            clean = lambda t: t.encode('utf-8', 'surrogateescape').decode('utf-8', 'replace'); text = ''; a = []
            for g in j['transcription']:
                text += g['text']
                for k in g.get('tokens', []):
                    if k['text'].startswith('[_'): continue
                    if k['text'].startswith(' ') or not a: a.append([k['text'], k['offsets']['from'] / 1000, k.get('t_dtw', -1) / 100])
                    else: a[-1][0] += k['text']
            out.append((clean(text), [(clean(w), t) for w, t, _ in a], [(clean(w), t) for w, _, t in a if t >= 0]))
        return out, max(0.01, took - load), load, peak / 1e6

class Sherpa:
    def __init__(s, name):
        import sherpa_onnx
        repo, sub, s.gain = {'kulak': ('ufakai/ufakzeka-kulak/resolve/886194bb06f71460169cd741e1fd8ed515fd9d1c', 'sherpa-onnx-tdt', 8), 'qitv': ('ozankaraali/qitv-asr-tr-parakeet/resolve/5f2c263bbf0305e900204fe1e903884edf8c9913', 'onnx', 1)}[name]
        f = {k: str(get(f'{repo}/{sub}/{v}', f'model/{name}/{v}')) for k, v in (('encoder', 'encoder.int8.onnx'), ('decoder', 'decoder.int8.onnx'), ('joiner', 'joiner.int8.onnx'), ('tokens', 'tokens.txt'))}
        s.mb = sum(os.path.getsize(v) for v in f.values()) / 1e6; s.name = name; s.rec = {}; s.load = {}
        s.make = lambda n: sherpa_onnx.OfflineRecognizer.from_transducer(**f, num_threads=n, model_type='nemo_transducer', decoding_method='greedy_search')
    def run(s, sounds, lang, dtw=True, threads=4):
        import psutil
        if threads not in s.rec: t0 = time.time(); s.rec = {threads: s.make(threads)}; s.load[threads] = time.time() - t0
        out, t0 = [], time.time()
        for x in sounds:
            q = s.rec[threads].create_stream(); q.accept_waveform(RATE, np.asarray(x * s.gain, np.float32)); s.rec[threads].decode_stream(q); r = q.result; a = []
            for k, t in zip(r.tokens, r.timestamps):
                if k[:1] in (' ', '\u2581') or not a: a.append([k.lstrip(' \u2581'), t])
                else: a[-1][0] += k
            out.append((r.text, [(w, t) for w, t in a], []))
        return out, time.time() - t0, s.load[threads], psutil.Process().memory_info().peak_wset / 1e6

# ---------- what is measured ----------
def show(**k): RESULT['rows'].append(k); print(json.dumps(k, ensure_ascii=False), flush=True)

def errors(what, sounds, texts, lang, engine):
    out, took, load, mem = engine.run(sounds, lang); total = wrong = 0; each = []; fr = fh = 0
    for (text, _, _), ref in zip(out, texts):
        a, b = words(ref, lang), words(text, lang)
        fr += sum(bool(FILL.match(w)) for w in a); fh += sum(bool(FILL.match(w)) for w in b)
        a, b = [w for w in a if not FILL.match(w)], [w for w in b if not FILL.match(w)]
        e, _ = pairs(a, b); total += len(a); wrong += e; each.append([e, len(a)])
    r = np.random.default_rng(1); n = np.array(each); boot = [100 * (q := n[r.integers(0, len(n), len(n))])[:, 0].sum() / q[:, 1].sum() for _ in range(1000)]
    show(part=what, wer=round(100 * wrong / total, 1), between=[round(float(np.percentile(boot, p)), 1) for p in (5, 95)], words=total, seconds=round(sum(map(len, sounds)) / RATE), speed=round(sum(map(len, sounds)) / RATE / took, 1), load=round(load, 1), mb_memory=round(mem), fillers_said=fr, fillers_written=fh)
    RESULT['texts'][what] = [[t, o[0].strip()] for t, o in list(zip(texts, out))[:14]]; RESULT['each'][what] = each

def times(clips, lang, engine):
    """Two sentences of two people joined without any pause: where does the first word of the second one begin?"""
    sounds, truth, texts = [], [], []
    for (x, a), (y, b) in zip(clips[0::2], clips[1::2]):
        x, y = x[:int(RATE * 9)] if False else x, y
        if len(x) + len(y) > RATE * 27: continue
        sounds.append(pad(np.concatenate([x, y]))); truth.append((0.4 + 0.01, 0.4 + len(x) / RATE + 0.01)); texts.append((words(a, lang), words(b, lang)))
    out, *_ = engine.run(sounds, lang)
    for kind, k in (('own', 1), ('dtw', 2)):
        off = {'pause': [], 'flowing': []}
        for o, t, (a, b) in zip(out, truth, texts):
            got = [(w, s) for v, s in o[k] for w in words(v, lang)]
            _, same = pairs(a + b, [w for w, _ in got])
            if 0 in same: off['pause'].append(got[same[0]][1] - t[0])
            if len(a) in same: off['flowing'].append(got[same[len(a)]][1] - t[1])
        for n, v in off.items():
            if len(v) >= 5: show(part='times', kind=kind, place=n, count=len(v), of=len(sounds), bias_ms=round(1000 * float(np.median(v))), median_ms=round(1000 * float(np.median(np.abs(v)))), p90_ms=round(1000 * float(np.percentile(np.abs(v), 90))))

if __name__ == '__main__':
    name, parts, to = sys.argv[1], sys.argv[2].split(','), sys.argv[3]; RESULT = dict(engine=name, rows=[], texts={}, each={})
    engine = {'turbo': lambda: Whisper('large-v3-turbo-q5_0'), 'small': lambda: Whisper('small-q5_1'), 'kulak': lambda: Sherpa('kulak'), 'qitv': lambda: Sherpa('qitv')}[name]()
    RESULT['mb'] = round(engine.mb); print(engine.name, RESULT['mb'], 'MB', flush=True)
    try:
        tr = fleurs('tr', 60) if set(parts) & {'temiz', 'oyun10', 'oyun5', 'zaman', 'bos', 'iki'} else []
        for p in parts:
            if p == 'temiz': errors(p, [pad(x) for x, _ in tr], [t for _, t in tr], 'tr', engine)
            if p in ('oyun10', 'oyun5'): errors(p, [mix(pad(x), int(p[4:]), i) for i, (x, _) in enumerate(tr)], [t for _, t in tr], 'tr', engine)
            if p == 'sohbet': c = talk(80); errors(p, [pad(x, .2, .2) for x, _ in c], [t for _, t in c], 'tr', engine)
            if p == 'ing': c = fleurs('en', 40); errors(p, [pad(x) for x, _ in c], [t for _, t in c], 'en', engine)
            if p == 'zaman': times(tr, 'tr', engine)
            if p == 'iki':
                s = [pad(x) for x, _ in tr[:15]]; _, took, _, _ = engine.run(s, 'tr', threads=2); show(part=p, threads=2, speed=round(sum(map(len, s)) / RATE / took, 1))
            if p == 'bos':
                s = [game(RATE * 10, 100 + i) * 0.03 for i in range(12)] + [np.random.default_rng(i).standard_normal(RATE * 10).astype(np.float32) * 0.0005 for i in range(6)]
                out, *_ = engine.run(s, 'tr'); show(part=p, minutes=len(s) / 6, invented=sum(len(words(o[0], 'tr')) for o in out), examples=[o[0].strip()[:60] for o in out if o[0].strip()][:8])
    finally: json.dump(RESULT, open(to, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
