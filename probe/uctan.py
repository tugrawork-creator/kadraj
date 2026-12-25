import os, re, subprocess, sys, time, threading, http.server, functools
import numpy as np, soundfile as sf
sys.path.insert(0, 'probe')
from measure2 import fleurs, pairs, words
out = subprocess.run([sys.executable, '-X', 'utf8', 'scripts/speech_model.py', 'model', 'tr-1'], capture_output=True, text=True, encoding='utf-8'); print(out.stdout, out.stderr[-1500:])
size, sha = re.search(r'Size = (\d+) Hash = (\w+)', out.stdout).groups()
p = 'windows/src/Speech/SpeechModel.cs'; s = open(p, encoding='utf-8').read(); t = re.sub(r'(Name = "tr-1", Size = )\d+(, Hash = ")\w*"', rf'\g<1>{size}\g<2>{sha}"', s); print('same as in the code:', s == t); open(p, 'w', encoding='utf-8').write(t)
b = subprocess.run(['cmd', '/c', 'build.cmd'], cwd='windows', capture_output=True, text=True, errors='replace'); print('build', b.returncode, [l for l in b.stdout.splitlines() if 'error' in l][:5])
clips = fleurs('tr', 60); rng = np.random.default_rng(4); all_, refs, at = [], [], 0
quiet = lambda s: (rng.standard_normal(int(16000 * s)) * 0.0006).astype(np.float32)
begins = []
for i, (x, ref) in enumerate(clips):
    x = x / np.sqrt(np.mean(x ** 2)) * 10 ** (rng.uniform(-34, -22) / 20); gap = quiet(6 if i % 9 == 8 else rng.uniform(0.3, 1.1)); begins.append(at / 16000); all_ += [x + quiet(len(x) / 16000 + 0.1)[:len(x)], gap]; at += len(x) + len(gap); refs.append(ref)
whole = np.concatenate(all_); sf.write('uzun.wav', whole, 16000, subtype='PCM_16'); print('sound', len(whole) / 16000, 's')
class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): print('   asked:', a[1], a[2], flush=True)
threading.Thread(target=http.server.ThreadingHTTPServer(('127.0.0.1', 8123), functools.partial(Quiet, directory='model')).serve_forever, daemon=True).start()
env = dict(os.environ, KADRAJ_SPEECH='http://127.0.0.1:8123/', KADRAJ_SETTINGS=os.path.abspath('ayar/settings.json')); os.makedirs('ayar', exist_ok=True)
for n in range(2):
    r = subprocess.run(['windows/build/Kadraj.exe', '--transcribe', 'tr', 'uzun.wav', 'metin.txt'], env=env, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=600); print(r.returncode, r.stdout[-1500:], r.stderr[-1500:])
if os.path.exists('ayar/log.txt'): print(open('ayar/log.txt', encoding='utf-8').read()[:3000])
rows = [l.rstrip('\n') for l in open('metin.txt', encoding='utf-8')]; text = [l.split(': ', 1)[1] for l in rows if re.match(r'\d', l)]; print(len(text), 'sentences for', len(refs)); print('\n'.join(rows[:25]))
a, b2 = words(' '.join(refs), 'tr'), words(' '.join(text), 'tr'); wrong, same = pairs(a, b2); print('wrong words: %.1f %% of %d' % (100 * wrong / len(a), len(a)))
