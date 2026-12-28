#!/usr/bin/env python3
"""Lets Kadraj for macOS or for Windows cut recordings by their text and divide it into subtitles.

    python3 scripts/compat_text.py <Kadraj program> <output folder> [<cases.json>]

Both apps have to come to the same result: a project that was edited on one system must have the same words, the same
subtitles and the same chapters on the other. Without a file of cases the script makes them up, always the same ones. The
output folder gets cases.json and text.txt, the results; compare those of two systems with diff.

Only the Mac still has speech written down by wiro.ai. What it tells about that is left out of text.txt.
"""
import json, os, random, subprocess, sys

TEXTS = {
    "tr": """Merhaba, bugün Kadraj ile ekran kaydı almayı göstereceğim.
Önce şey uygulamayı açıyoruz ve sağ üstteki kırmızı düğmeye basıyoruz.
Iıı, şey, kayıt bittikten sonra düzenleyici kendiliğinden açılıyor.
Dr. Ayşe Yılmaz 3. katta, II. Murat Caddesi No. 5'te oturuyor.
Bu çok güzel bir özellik, çünkü iki gün önce yoktu.
Hem de ücretsiz; ya da en azından şimdilik öyle!
Peki neden böyle yaptık? Bunu birazdan anlatacağım.
Yani, hani, işte bu kadar kolay…
1.250 TL'lik ürün %20 indirimle 999,90'a düştü.
“Başlat” düğmesine bastığınızda üç saniyelik bir geri sayım başlar.
Gelmiş geçmiş en iyi sürüm mü, bilmiyorum.
Kâğıt üzerinde güzel görünüyor ama gerçekte öyle değil.
www.ornek.com.tr adresine gidin, sonra giriş yapın.
Eee... nerede kalmıştık? Hmm, tamam.
Bana yardım ettiğin için teşekkür ederim Ahmet Bey.
İstanbul'un en kalabalık caddesinde, yeni açılan mağazanın önünde bekliyorduk.
Ne kadar sürer, ne yazık ki ben de bilmiyorum.
Bir şey söyleyeceğim, o şey önemli, falan filan.
Kamerayı açınca görüntü kendiliğinden sağ alta yerleşiyor.
Toplam yedi yüz elli bin kişi, yani yarım milyon değil, izledi.
iPhone ile çekilen videoyu da ekleyebilirsin.
Hmm hmm, ııı, ığğ, öö, eeeh, emm, hımm.
Saat 10:30'da başlıyoruz - ya da 11'de.""",
    "en": """Hi everyone, today I'm going to show you how to record your screen.
Uh, so, first of all, we open the app and click on the red button.
Dr. Smith lives at 5 Main St. in the U.S. and works for Acme Inc.
You know, it's kind of hard to explain because of the new version.
What do you want to do? I want to stop it!
Well, actually, that's it.
The first two hundred users get a free license, don't they?
Mm hmm. Uh huh. Um, let me think...
I like that because it is, like, basically the best of the two.
She said “no one has to pay for it” and left.
It costs $19.99, e.g. for students, i.e. nothing.
Right, I mean, we're used to it, aren't we?
Mr. and Mrs. Jones went to New York City at 9 a.m. on Monday.
the end""",
    "de": """Ähm, also wir öffnen jetzt das Programm und drücken auf den roten Knopf.
Das ist halt sozusagen der Anfang, z. B. um 10:30 Uhr.
Straße, Größe und Übung: alles neu. Äh, äääh, öhm!
Am 3. Mai kommt er wieder.""",
    "fr": """Euh, bonjour à tous, c’est du coup la nouvelle version.
Voilà, c’est tout ! Genre, en fait, ben…
« Démarrer » se trouve en haut à droite.""",
    "es": """Eh, bueno, ¿cómo estás? ¡Muy bien!
Este vídeo es, o sea, muy corto; digamos dos minutos.""",
    "ru": """Ну, типа, это новая версия. Эээ, вот так.
Ёлка, Ђорђе и Їжак: всё как бы просто.""",
    "el": """Καλημέρα, σήμερα θα δούμε τη νέα έκδοση.
Ώρα να ξεκινήσουμε; Έτσι απλά, Όλγα.""",
    "pl": """Yyy, dzień dobry, jakby to powiedzieć, w sensie tak.
Łódź, Źdźbło i Żółw.""",
    "ar": """مرحبا، اليوم سنرى النسخة الجديدة.
هل هذا سهل؟ نعم، سهل جدا!""",
    "he": "שלום לכולם, היום נראה את הגרסה החדשה.",
    "hi": "नमस्ते, आज हम नया संस्करण देखेंगे। यह बहुत आसान है।",
    "ko": "안녕하세요, 오늘은 새 버전을 보여 드리겠습니다.",
    "ja": "今日 は 新しい バージョン を 紹介 し ます 。 とても 簡単 です ね ！ Kadraj を 開い て ください 。",
    "zh": "大家好 ， 今天 我们 来 看看 新 版本 。 点击 这个 按钮 ， 就 可以 了 。",
    "": """Ok 🎉 harika 👍🏽 !
Og\u0306uz ve E\u0301mile, i\u0307yi.
- … ( [ » “ “tamam” (evet)""",
}
FILLERS = {"tr": ["ııı", "Iı,", "şey", "eee", "hmm", "yani,", "hani"], "en": ["uh", "Um,", "like,", "you", "know,", "hmm"], "de": ["ähm", "äh,", "halt"]}
# What no text should have, but files can.
STRANGE = ["", " ", "\u00a0", "a\u00a0b", "\t", "x\u0000y", "\u200b", "’", "\"", "...", "…", ".", ",", "?!", "—", "’tis", "iOS", "ŞEY", "IŞIK", "İ", "ǅ", "ß", "ŉ", "ÿ", "Ÿ", "₺", "50%", "%50", "１２", "ｶﾞ", "😀", "👨‍👩‍👧"]
CHAPTERS = [
    '{"titles":["Kadraj ile kayıt","Kadraj ile  kayıt","<b>Bir</b>","%s"],"description":"Bu videoda <Kadraj> var.\\r\\n\\r\\n\\r\\n• Kayıt\\n• Düzenleme\\n  \\n%s","chapters":[{"sentence":1,"title":"Giriş"},{"sentence":3,"title":"Ayarlar"},{"sentence":3,"title":"Aynı"},{"sentence":5,"title":"  Dışa   aktarma "},{"sentence":6,"title":""},{"sentence":7,"title":"Son"},{"sentence":900,"title":"Yok"}]}' % ("uzun " * 40, "kelime 🎉 " * 600),
    'Here you are: {"titles":["One"],"description":"","chapters":[{"sentence":2,"title":"A"},{"sentence":4,"title":"B"}]} Bye!',
    '{"titles":[],"description":"","chapters":[]}', "sorry", '{"titles":["x"], "description": 5}',
]


def words_of(r, language, sentences):
    """Sentences as lists of words, a little mixed up."""
    lines = TEXTS[language].split("\n")
    result = []
    for _ in range(sentences):
        line = [w for w in r.choice(lines).split(" ") if w]
        if r.random() < 0.2: line = [w for l in r.sample(lines, min(3, len(lines))) for w in l.split(" ") if r.random() < 0.6]
        if r.random() < 0.15: r.shuffle(line)
        for k in range(len(line), -1, -1):
            if language in FILLERS and r.random() < 0.06: line.insert(k, r.choice(FILLERS[language]))
            if r.random() < 0.01: line.insert(k, r.choice(STRANGE))
        if r.random() < 0.1 and line: line = line[:-1]
        if r.random() < 0.05: line += words_of(r, language, 1)[0] * 3
        result.append(line)
    return result


def spoken(r, language, sentences, tidy):
    """A transcript, and how long its recording is."""
    t, last, result = r.choice([0, 0.02, 1.3, 4]), 0, []
    for line in words_of(r, language, sentences):
        words = []
        for text in line:
            length = r.choice([0.05, 0.12, 0.2, 0.3, 0.45, 0.8]) + 0.02 * len(text)
            word = {"text": text, "start": round(t, 3), "end": round(t + length, 3)}
            gap = r.choice([0, 0, 0, 0.01, 0.05, 0.13, 0.26, 0.4, 0.55, 1.2]) if r.random() < 0.9 else r.choice([2.5, 7])
            if tidy:
                word["from"] = round(max(last, t - min(0.4, gap / 2)), 3)
                last = word["to"] = round(t + length + min(0.4, gap / 2), 3)
            words.append(word)
            t += length + gap
            if not tidy and r.random() < 0.03: t -= r.choice([0.3, 1, 3])
        result.append({"words": words})
        t = max(0, t + r.choice([0, 0.2, 0.7, 1.5, 3]))
    return result, round(t + r.choice([0, 0.5, 2]), 3)


def clips_of(r, duration, number):
    """One to eight parts of the recording, in order."""
    cuts = sorted(round(r.uniform(0, duration), r.choice([1, 3, 6])) for _ in range(2 * number - 2))
    edges = [0.0] + cuts + [duration] if r.random() < 0.7 else sorted([round(r.uniform(0, duration / 4), 3)] + cuts + [round(r.uniform(duration * 0.75, duration), 3)])
    clips = []
    for k in range(0, len(edges), 2):
        if edges[k + 1] - edges[k] < 0.05: continue
        clips.append({"id": f"00000000-0000-4000-8000-{k:012}", "sourceStart": edges[k], "sourceEnd": edges[k + 1], "speed": r.choice([1, 1, 1, 1, 1.25, 1.5, 2, 3, 0.5, 8])})
    return clips or [{"id": "00000000-0000-4000-8000-000000000000", "sourceStart": 0.0, "sourceEnd": duration, "speed": 1}]


def sound_of(r, language):
    """How loud somebody is, and what a recognition has heard: words that are a little beside their places, or nowhere."""
    step, levels, counts, words, t = 0.005, [], [], [], 0
    quiet, loud = 10 ** r.uniform(-9, -5), 10 ** r.uniform(-4, -1.5)
    if r.random() < 0.05: loud = quiet = 0
    for line in words_of(r, language, r.randint(1, 5)):
        heard = []
        for text in line:
            pause, length = r.choice([0, 0, 10, 25, 60, 150, 420]), r.randint(12, 110)
            levels += [quiet, loud * r.uniform(0.3, 1.5)]
            counts += [pause, length]
            t += pause
            word = {"text": text, "start": round(max(0, t * step + r.gauss(0, 0.06)), 3)}
            if r.random() < 0.9: word["end"] = round(word["start"] + r.choice([0.96, length * step]), 3)
            if r.random() < 0.04: word.pop("start")
            if r.random() < 0.97: heard.append(word)
            if r.random() < 0.02: heard.append({"text": "Evet.", "start": round(word.get("start", 0) + 3, 3), "end": round(word.get("start", 0) + 3.2, 3)})
            t += length
        sentence = {"text": " ".join(line), "start": heard[0].get("start", 0) if heard else 0, "end": round(t * step, 3), "words": heard}
        if r.random() < 0.06: sentence.pop("words")
        words.append(sentence)
    levels.append(quiet)
    counts.append(r.choice([0, 100, 400]))
    duration = max(0.5, round(sum(counts) * step + r.choice([0, 0.002, 0.3]), 3))
    parts = [{"start": c["sourceStart"], "end": c["sourceEnd"]} for c in clips_of(r, duration, r.choice([1, 1, 2, 4]))]
    answer = json.dumps({"version": 1, "language": language or None, "segments": words}, ensure_ascii=False)
    return {"duration": duration, "levels": levels, "counts": counts, "noise": [r.uniform(0.6, 1.4) for _ in range(97)], "parts": parts,
            "longest": r.choice([720000, 1500, 4000]), "answers": [answer, answer, '{"segments":[]}', answer]}


def make(number):
    r = random.Random(1000 + number)
    language = r.choice(["tr"] * 12 + ["en"] * 7 + list(TEXTS))
    sentences, duration = spoken(r, language, r.choice([1, 2, 4, 7, 12, 20]), r.random() < 0.75)
    covered = [{"start": c["sourceStart"], "end": c["sourceEnd"]} for c in clips_of(r, duration, r.choice([1, 1, 2, 3]))]
    words = [w for s in sentences for w in s["words"]]
    style = {"visible": True, "look": r.choice(["box", "outline"]), "length": r.choice(["twoLines", "twoLines", "oneLine", "fewWords"]),
             "position": r.choice(["bottom", "middle", "top"]), "size": r.choice([1, 1, 0.5, 0.8, 1.4, 2])}
    project = {
        "formatVersion": 1, "id": "00000000-0000-4000-8000-000000000001", "name": "text", "createdAt": 818160106, "duration": duration,
        "screen": {"file": "screen.mov", "kind": "display", "pixelWidth": 2880, "pixelHeight": 1800, "scale": 2, "title": ""},
        "style": {"aspect": r.choice(["auto", "auto", "landscape16x9", "portrait9x16", "square", "portrait4x5", "standard4x3"])},
        "clips": clips_of(r, duration, r.choice([1, 1, 2, 4, 8])), "subtitles": style,
        "corrections": [{"start": w["start"], "was": w["text"], "text": r.choice(["", "Kadraj", "iki kelime", " üç  kelime birden,", "🎉"])} for w in words if r.random() < 0.05],
    }
    steps = []
    for _ in range(r.randint(2, 6)):
        kind, first = r.choice(["cut", "cut", "restore", "correct"]), r.randint(0, max(1, int(len(words) * 1.2)))
        last = first + r.choice([0, 0, 1, 2, 5, 12, 40])
        text = " ".join(w["text"] for w in words[first:last + 1]).split(" ")
        for _ in range(r.randint(0, 3)):
            at = r.randint(0, len(text))
            if r.random() < 0.5: text.insert(at, r.choice(["yeni", "Kadraj", "iki", ","]))
            elif text: text.pop(at - 1)
        steps.append({"do": kind, "first": first, "last": last, "text": " ".join(text) if kind == "correct" else ""})
    case = {"name": f"{number} {language}", "project": project, "transcript": {"formatVersion": 1, "language": language, "engine": "wiro", "covered": covered, "sentences": sentences},
            "steps": steps, "answer": r.choice(CHAPTERS)}
    if r.random() < 0.4:
        older, _ = spoken(r, language, r.choice([2, 8]), True)
        case["older"] = {"language": r.choice([language, language, language, "de", ""]), "engine": "wiro", "sentences": older, "covered": [{"start": 0.0, "end": round(duration / 2, 3)}]}
    if number % 3 == 0: case["sound"] = sound_of(r, language)
    return case


def main():
    program, output = sys.argv[1:3]
    os.makedirs(output, exist_ok=True)
    cases = os.path.join(output, "cases.json")
    if len(sys.argv) > 3:
        with open(sys.argv[3], encoding="utf-8") as f: text = f.read()
    else: text = json.dumps({"all": [make(i) for i in range(400)]}, ensure_ascii=False, separators=(",", ":"))
    with open(cases, "w", encoding="utf-8") as f: f.write(text)
    results = os.path.join(output, "text.txt")
    subprocess.run([program, "--text", cases, results], check=True)
    with open(results, encoding="utf-8") as f: lines = f.read().split("\n")
    kept, is_wiro, seen = [], False, 0
    for line in lines:
        # Only the Mac asks Wiro. What that costs and what a made-up answer becomes is the end of what is told about a sound: a
        # text, which begins with its language. The next one is that of the case, and every system has to agree on it.
        if line.startswith("== "): is_wiro = False
        elif line.startswith("tape costs:"): is_wiro, seen = True, 0
        elif is_wiro and line.startswith("language:"):
            seen += 1
            is_wiro = seen < 2
        if not is_wiro and not line.startswith("cost:"): kept.append(line)
    with open(results, "w", encoding="utf-8", newline="\n") as f: f.write("\n".join(kept).rstrip("\n") + "\n")


if __name__ == "__main__": main()
