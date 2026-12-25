"""When does a word begin, as the recognizer says it, and as one hears it? measure3.py <kulak|qitv> <out.json>
Only recordings with a quiet beginning and a clear first sound count; two sentences are joined there, with and without a pause."""
import json, sys
import numpy as np
import measure2
from measure2 import Sherpa, fleurs, pad, pairs, words, RATE, level

def onset(x):
    """The first clear sound in samples, or None: too much noise, or no silence in front."""
    n = 80; e = np.sqrt(np.array([np.mean(x[i:i + 2 * n] ** 2) for i in range(0, len(x) - 2 * n, n)])); top = np.percentile(e, 95)
    loud = np.nonzero(e > top * 0.12)[0]
    if not len(loud) or loud[0] < 40: return None
    k = loud[0]
    # A click is over at once; speech goes on.
    if np.mean(e[k:k + 20] > top * 0.08) < 0.8 or np.percentile(e[:k - 6], 90) > top * 0.03: return None
    while k > 0 and e[k - 1] > top * 0.05: k -= 1
    last = loud[-1]
    return k * n, (last + 2) * n

def main():
    measure2.edges = lambda x: (0, len(x) - 1)   # whole, with the silence in front
    name, to = sys.argv[1:3]; engine = Sherpa(name); clips = []
    for x, text in fleurs('tr', 330):
        x = level(np.asarray(x, np.float32)); o = onset(x)
        if o and o[1] - o[0] < RATE * 11: clips.append((x[o[0]:o[1]], words(text, 'tr')))
    print(len(clips), 'clear beginnings', flush=True); rows = []
    for gap in (0, 0.25, 0.8):
        sounds, truth, texts = [], [], []
        for (x, a), (y, b) in zip(clips[0::2], clips[1::2]):
            quiet = (np.random.default_rng(7).standard_normal(int(RATE * gap)) * 0.0003).astype(np.float32)
            sounds.append(pad(np.concatenate([x, quiet, y]))); truth.append((0.4, 0.4 + len(x) / RATE + gap)); texts.append((a, b))
        out, *_ = engine.run(sounds, 'tr'); first, second = [], []
        for o, t, (a, b) in zip(out, truth, texts):
            got = [(w, s) for v, s in o[1] for w in words(v, 'tr')]; _, same = pairs(a + b, [w for w, _ in got])
            if 0 in same: first.append(got[same[0]][1] - t[0])
            if len(a) in same: second.append(got[same[len(a)]][1] - t[1])
        for what, v in (('first', first), ('second', second)):
            v = 1000 * np.array(v); r = dict(engine=name, gap=gap, word=what, count=len(v), p10=round(float(np.percentile(v, 10))), median=round(float(np.median(v))), p90=round(float(np.percentile(v, 90))),
                                              near=round(100 * float(np.mean(np.abs(v - np.median(v)) < 120))))
            rows.append(r); print(json.dumps(r), flush=True)
    json.dump(rows, open(to, 'w'))
main()
