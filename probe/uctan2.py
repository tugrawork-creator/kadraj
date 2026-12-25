"""Kadraj writes down long recordings by itself, in both languages: even speech, a player who whispers and shouts, and a voice that swells."""
import functools, http.server, os, re, subprocess, sys, threading, time
import numpy as np, soundfile as sf
sys.path.insert(0, 'probe')
from measure2 import fleurs, pairs, words
lang = sys.argv[1]; name = lang + '-1'
out = subprocess.run([sys.executable, '-X', 'utf8', 'scripts/speech_model.py', 'model', name], capture_output=True, text=True, encoding='utf-8'); print(out.stdout, out.stderr[-1500:])
size, sha = re.search(r'Size = (\d+) Hash = (\w+)', out.stdout).groups()
p = 'windows/src/Speech/SpeechModel.cs'; s = open(p, encoding='utf-8').read(); t = re.sub(rf'(Name = "{name}", Size = )\d+(, Hash = ")\w*"', rf'\g<1>{size}\g<2>{sha}"', s); print('same as in the code:', s == t); open(p, 'w', encoding='utf-8').write(t)
q = 'windows/src/Speech/SpeechSound.cs'; own = open(q, encoding='utf-8').read()
def build(way):
    x = own
    if way:
        reach, less, more = way
        x, a = re.subn(r'const int Reach = \d+;', f'const int Reach = {reach};', x); x, b = re.subn(r'const double Less = \d+, More = \d+;', f'const double Less = {less}, More = {more};', x); assert a == b == 1
    open(q, 'w', encoding='utf-8').write(x)
    b = subprocess.run(['cmd', '/c', 'build.cmd'], cwd='windows', capture_output=True, text=True, errors='replace'); assert b.returncode == 0, b.stdout[-2000:]
clips = fleurs(lang, 60); rng = np.random.default_rng(4); R = 16000
def room(n):
    x = np.cumsum(rng.standard_normal(n + 400)); x = x - np.convolve(x, np.ones(401) / 401, 'same'); x = x[:n] / np.sqrt(np.mean(x[:n] ** 2)); return (x * 10 ** (-56 / 20)).astype(np.float32)
def make(kind, file):
    all_, refs = [], []
    for i, (x, ref) in enumerate(clips):
        x = x / np.sqrt(np.mean(x ** 2)); db = {'even': rng.uniform(-34, -22), 'player': rng.uniform(-46, -10), 'swell': -28}[kind]
        curve = db + (12 * np.sin(2 * np.pi * (np.arange(len(x)) / R / 5 + rng.uniform())) if kind == 'swell' else 0)
        all_ += [(x * 10 ** (curve / 20)).astype(np.float32), np.zeros(int(R * (6 if i % 9 == 8 else rng.uniform(0.3, 1.1))), np.float32)]; refs.append(ref)
    whole = np.concatenate(all_); whole = np.clip(whole + room(len(whole)), -1, 1); sf.write(file, whole, R, subtype='PCM_16'); return len(whole) / R, refs
class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
threading.Thread(target=http.server.ThreadingHTTPServer(('127.0.0.1', 8123), functools.partial(Quiet, directory='model')).serve_forever, daemon=True).start()
env = dict(os.environ, KADRAJ_SPEECH='http://127.0.0.1:8123/', KADRAJ_SETTINGS=os.path.abspath('ayar/settings.json')); os.makedirs('ayar', exist_ok=True)
sounds = {k: make(k, k + '.wav') for k in ('even', 'player', 'swell')}
for title, way in (('all by the same', (150, 0, 0)), ('as in the code', None), ('quick', (60, 12, 18)), ('slow', (400, 12, 18)), ('strong', (150, 20, 28))):
    build(way); row = []
    for kind, (length, refs) in sounds.items():
        at = time.time(); r = subprocess.run(['windows/build/Kadraj.exe', '--transcribe', lang, kind + '.wav', kind + '.txt'], env=env, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=600); took = time.time() - at
        if r.returncode: print(kind, r.returncode, r.stdout[-800:], r.stderr[-800:]); continue
        rows = [l.rstrip('\n') for l in open(kind + '.txt', encoding='utf-8')]; text = [l.split(': ', 1)[1] for l in rows if re.match(r'\d', l)]
        a, b = words(' '.join(refs), lang), words(' '.join(text), lang); wrong, _ = pairs(a, b); row.append(f'{kind} {100 * wrong / len(a):.1f} % ({len(b)} for {len(a)}, {took:.0f} s for {length:.0f})')
        if way is None and kind == 'player': print('\n'.join(rows[:12]))
    print(f'{lang} {title}:', '; '.join(row), flush=True)
if os.path.exists('ayar/log.txt'): print(open('ayar/log.txt', encoding='utf-8').read()[:3000])
