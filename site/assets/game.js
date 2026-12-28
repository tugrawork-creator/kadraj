/* kadraj.space: a small game. On the home page it runs by itself in the preview of Kadraj's window: when something good
   happens in it, the shortcut goes down and the last seconds become a clip, the way Kadraj does it with real games.
   On the page for gamers (.arcade) the visitor plays and presses the key.
   Nothing is filmed: the last seconds are remembered as numbers, and the clip draws them again. */
addEventListener('DOMContentLoaded', () => {
  const hero = document.getElementById('play'), scene = hero?.querySelector('.scene,.arcade'), arcade = scene?.classList.contains('arcade');
  const canvas = scene?.querySelector('.window canvas,.pitch canvas'), ctx = canvas?.getContext('2d');
  if (!ctx || !scene.offsetWidth) return; // on a Mac another picture stands there
  const $ = s => scene.querySelector(s), say = hero.dataset;
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches || navigator.connection?.saveData === true;
  const FPS = 60, KEEP = (arcade ? 10 : 5) * FPS, MEMORY = KEEP + FPS, SPEED = 330 / FPS;

  /* ---------- pictures ---------- */
  const load = name => { const i = new Image(); i.src = `/assets/land/${name}.webp`; return i; };
  const sky = load('sky-1280'), hills = [['far', .4398, .05], ['mid', .5602, .11], ['near', .6157, .22]].map(([name, top, pace]) => ({ image: load(name), top, pace }));

  /* ---------- the world: a line of ground, rocks to jump over, stars to take ---------- */
  let seed = 11;
  const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
  const ground = x => 10 * Math.sin(x / 310) + 6 * Math.sin(x / 127 + 1); // how much higher the ground is at x
  const RUNNER = 0, things = [];
  let end = 700, waves = 0;
  const grow = until => {
    while (end < until) {
      const wide = 26 + random() * 20, x = end;
      things.push({ rock: true, x, w: wide, h: 30 + random() * 22, kind: random() });
      if (++waves % 2 === 0) for (let n = 0, all = 3 + (waves % 4 === 0 ? 2 : 0); n < all; n++) { // a row of stars above the rock
        const a = n / (all - 1) - .5;
        things.push({ star: true, x: x + a * 220, y: 178 - a * a * 260, row: waves, last: n === all - 1, all });
      }
      end += 430 + random() * 260;
    }
  };

  /* ---------- one step ---------- */
  const past = []; // what was on the screen in each of the last steps
  let step = 0, way = 0, y = 0, fall = 0, air = 0, hurt = 0, moment = -1e9, rows = {};
  let visitor = false, pace = 1, points = 0, lives = 3; // while the visitor plays
  const words = []; // what is written into the picture: when, where, what
  const write = (text, x, high, big) => words.push({ from: step, text, x, high, big });
  const jump = () => { if (air < 2 && !hurt) { fall = air ? 9.6 : 12.4; air++; } };
  const advance = () => {
    step++;
    way += SPEED * pace * (hurt ? .35 : 1); grow(way + 2600);
    if (!hurt && !visitor) { // it plays by itself, and not perfectly
      const next = things.find(t => t.rock && !t.done && t.x > way);
      if (next && !air && next.x - way < 78 + 14 * Math.sin(next.x)) jump();
      else if (next && air === 1 && fall < -1 && things.some(t => t.star && !t.taken && t.y > 160 && Math.abs(t.x - way - 60) < 40)) jump();
    }
    if (air) { y += fall; fall -= .62; if (y <= 0) { y = 0; fall = 0; air = 0; } }
    if (hurt) hurt--;
    for (const t of things) {
      const d = t.x - way;
      if (d > 80 || d < -80) continue;
      if (t.rock && !t.done && Math.abs(d) < t.w / 2 + 12 && y < t.h - 8) { t.done = true; hurt = 40; fall = 5; air = 2; lives--; write(say.ouch, t.x, 120); }
      if (t.star && !t.taken && Math.hypot(d, t.y - y - 26) < 46) {
        t.taken = step; rows[t.row] = (rows[t.row] || 0) + 1; points += 10;
        write('+10', t.x, t.y + 24);
        if (rows[t.row] === t.all) { moment = step; points += 250; write('+250', t.x + 40, 240, true); }
      }
    }
    past.push({ step, way, y, air, hurt });
    if (past.length > MEMORY) past.shift();
    if (step % 120 === 0) while (things[0] && things[0].x < way - 9000) things.shift();
    if (words.length > 40) words.splice(0, 10);
  };

  /* ---------- drawing one remembered moment ---------- */
  const star = (c, x, y, r, turn) => {
    c.beginPath();
    for (let n = 0; n < 10; n++) { const a = turn + n * Math.PI / 5, q = n % 2 ? r * .46 : r; c.lineTo(x + q * Math.sin(a), y - q * Math.cos(a)); }
    c.closePath();
  };
  const fox = (c, m) => { // about 74 wide, its feet on 0,0
    const run = m.way / 21, up = m.air ? 1 : 0, bob = up ? 0 : Math.abs(Math.sin(run)) * 3;
    c.save(); c.translate(0, -m.y - bob);
    if (m.hurt) c.rotate(-.5 * Math.sin(m.hurt / 40 * Math.PI)); else if (up) c.rotate(-.14);
    c.lineCap = c.lineJoin = 'round';
    c.strokeStyle = '#7a2f22'; c.lineWidth = 6; // legs
    for (const [x, o] of [[-15, 0], [-9, 1.9], [13, 3.1], [19, 5]]) { const a = up ? (x < 0 ? -.9 : .9) : Math.sin(run + o) * .85; c.beginPath(); c.moveTo(x, -16); c.lineTo(x + 15 * Math.sin(a), -16 + 15 * Math.cos(a)); c.stroke(); }
    const wag = Math.sin(run * .7) * 5 - up * 9;
    c.fillStyle = '#ff7a35'; // tail
    c.beginPath(); c.moveTo(-20, -24); c.quadraticCurveTo(-42, -20 + wag, -56, -36 + wag); c.quadraticCurveTo(-50, -52 + wag, -36, -42 + wag); c.quadraticCurveTo(-26, -36, -18, -32); c.fill();
    c.fillStyle = '#ffe7d2'; c.beginPath(); c.moveTo(-56, -36 + wag); c.quadraticCurveTo(-51, -51 + wag, -42, -45 + wag); c.quadraticCurveTo(-48, -38 + wag, -47, -30 + wag); c.quadraticCurveTo(-53, -31 + wag, -56, -36 + wag); c.fill();
    c.fillStyle = '#ff7a35'; c.beginPath(); c.ellipse(0, -25, 25, 12.5, -.06, 0, 7); c.fill();
    c.fillStyle = '#ffa35e'; c.beginPath(); c.ellipse(1, -31, 19, 5, -.06, 0, 7); c.fill(); // the sun on its back
    c.fillStyle = '#2b9a7a'; c.beginPath(); c.moveTo(10, -36); c.lineTo(22, -22); c.lineTo(28, -29); c.lineTo(19, -42); c.fill(); // a scarf in the colour of its hoodie
    c.fillStyle = '#ff7a35'; // head
    c.beginPath(); c.moveTo(17, -44); c.lineTo(20, -58); c.lineTo(28, -49); c.quadraticCurveTo(38, -46, 50, -35); c.quadraticCurveTo(36, -27, 24, -30); c.quadraticCurveTo(15, -35, 17, -44); c.fill();
    c.fillStyle = '#ffe7d2'; c.beginPath(); c.moveTo(50, -35); c.quadraticCurveTo(38, -27, 25, -30); c.quadraticCurveTo(33, -36, 50, -35); c.fill();
    c.fillStyle = '#2b1430'; c.beginPath(); c.moveTo(20, -58); c.lineTo(21.6, -53); c.lineTo(23.6, -54); c.fill();
    c.beginPath(); c.arc(49, -35, 2.4, 0, 7); c.fill(); c.beginPath(); c.arc(32.5, -41, 2.2, 0, 7); c.fill();
    c.restore();
  };
  const draw = (c, w, h, m, clip) => { // clip: null, or what was kept of the world
    const { things: near, words: said } = clip || { things, words };
    c.clearRect(0, 0, w, h); // behind it lies the still picture
    /* the picture is 16:9 and covers the place it has; on a high screen the land keeps to the ground */
    const unit = h / 470, wide = Math.max(w, h * 16 / 9), high = wide * 9 / 16;
    const base = h * (clip || arcade ? .82 : .74), at = w * .29, shift = m.way; // in the window its button for a screenshot stands below the ground
    if (sky.complete && sky.naturalWidth) c.drawImage(sky, (w - wide) / 2, (h - high) * .5, wide, high);
    for (const { image, top, pace } of hills) {
      if (!image.complete || !image.naturalWidth) continue;
      const s = high * 2 / 1.0, W = s * 16 / 9, H = W * image.naturalHeight / image.naturalWidth; // a round is two pictures wide
      let x = -((shift * pace * unit) % W);
      const y0 = (h - high) * .5 + top * high + (clip || arcade ? 0 : -high * .035);
      for (; x < w; x += W) c.drawImage(image, x, y0, W + 1, H);
    }
    const place = x => at + (x - m.way) * unit, floor = x => base - ground(x) * unit; // from the world to the picture
    const from = m.way - at / unit, to = m.way + (w - at) / unit;
    c.beginPath(); c.moveTo(-2, h + 2);
    for (let x = from - 12; x < to + 24; x += 14) c.lineTo(place(x), floor(x));
    c.lineTo(w + 2, h + 2); c.closePath();
    const soil = c.createLinearGradient(0, base - 20 * unit, 0, h); soil.addColorStop(0, '#241a45'); soil.addColorStop(.5, '#17112f'); soil.addColorStop(1, '#100c22');
    c.fillStyle = soil; c.fill();
    c.strokeStyle = 'rgba(255,170,120,.55)'; c.lineWidth = 2.2 * unit; c.stroke();
    c.save();
    for (let n = Math.floor(from / 46); n * 46 < to; n++) { // grass
      const x = n * 46 + (n * 37 % 29), X = place(x), Y = floor(x); c.fillStyle = '#241a45';
      c.beginPath(); c.moveTo(X - 6 * unit, Y + 2); c.lineTo(X - 5 * unit, Y - (7 + n * 13 % 6) * unit); c.lineTo(X - 1 * unit, Y); c.lineTo(X + 2 * unit, Y - (10 + n * 7 % 5) * unit); c.lineTo(X + 5 * unit, Y + 2); c.fill();
    }
    c.restore();
    for (const t of near) {
      if (t.x < from - 80 || t.x > to + 80) continue;
      const X = place(t.x);
      if (t.rock) {
        const Y = floor(t.x) + 5 * unit, r = t.w / 2 * unit, H = t.h * unit;
        c.fillStyle = '#4a3270'; c.beginPath(); c.moveTo(X - r * 1.25, Y); c.lineTo(X - r * .8, Y - H * .7); c.lineTo(X - r * .1, Y - H); c.lineTo(X + r * .7, Y - H * .78); c.lineTo(X + r * 1.3, Y); c.fill();
        c.fillStyle = '#c0637f'; c.beginPath(); c.moveTo(X - r * .1, Y - H); c.lineTo(X + r * .7, Y - H * .78); c.lineTo(X + r * 1.3, Y); c.lineTo(X + r * .35, Y - H * .42); c.fill();
      } else if (!t.taken || t.taken > m.step) {
        const Y = base - t.y * unit + Math.sin(m.step / 14 + t.x) * 3 * unit, r = 13 * unit;
        c.fillStyle = 'rgba(255,214,120,.22)'; c.beginPath(); c.arc(X, Y, r * 2, 0, 7); c.fill();
        c.fillStyle = '#ffd86b'; star(c, X, Y, r, Math.sin(m.step / 30 + t.x) * .3); c.fill();
      } else if (m.step - t.taken < 22) { // taken: a ring that opens
        const p = (m.step - t.taken) / 22;
        c.strokeStyle = `rgba(255,216,107,${1 - p})`; c.lineWidth = 3 * unit; c.beginPath(); c.arc(X, base - t.y * unit, (12 + 34 * p) * unit, 0, 7); c.stroke();
      }
    }
    c.save(); c.translate(at, floor(m.way)); c.scale(unit * 1.2, unit * 1.2);
    c.fillStyle = 'rgba(8,5,24,.34)'; c.beginPath(); c.ellipse(0, 2, 30 - Math.min(m.y / 9, 14), 4, 0, 0, 7); c.fill();
    fox(c, m); c.restore();
    c.textAlign = 'center';
    for (const t of said) {
      const age = m.step - t.from; if (age < 0 || age > (t.big ? 80 : 45)) continue;
      const p = age / (t.big ? 80 : 45), size = (t.big ? 52 : 26) * unit * Math.min(1, .6 + age / 12);
      c.globalAlpha = p > .7 ? (1 - p) / .3 : 1; c.font = `800 ${size}px Manrope,sans-serif`; c.lineWidth = size / 5; c.lineJoin = 'round'; c.strokeStyle = 'rgba(30,16,60,.7)'; c.fillStyle = '#ffd86b';
      const X = place(t.x), Y = Math.max(size, base - (t.high + 44 * p) * unit); c.strokeText(t.text, X, Y); c.fillText(t.text, X, Y); c.globalAlpha = 1;
    }
  };

  /* ---------- on the screen ---------- */
  const fit = (c, box) => { const k = Math.min(devicePixelRatio || 1, 1.75), W = box.clientWidth, H = box.clientHeight, w = Math.round(W * k), h = Math.round(H * k); if (c.width !== w || c.height !== h) { c.width = w; c.height = h; } return [W, H, k]; };
  const paint = (c, m, clip) => { const [w, h, k] = fit(c, c); if (!w) return; const x = c.getContext('2d'); x.setTransform(k, 0, 0, k, 0, 0); draw(x, w, h, m, clip); };
  const pictures = Promise.all([sky, ...hills.map(l => l.image)].map(i => i.decode().catch(() => {})));
  const take = () => { // the last seconds, and the part of the world they were in
    const moments = past.slice(-KEEP), first = moments[0].way - 1200, end = moments[moments.length - 1].way + 1200;
    return { moments, things: things.filter(t => t.x > first && t.x < end).map(t => ({ ...t })), words: [...words], at: 0 };
  };
  if (arcade) { play(); return; }

  /* ---------- on the home page ---------- */
  const small = $('.card canvas'), line = $('.card s'), told = $('output'), pause = $('.hold');
  let clip = null, last = 0, rest = 0, seen = true, held = still, beat = 0, kept = 0;
  const frame = now => {
    beat = 0;
    const running = !held && seen && !document.hidden;
    let ran = 0; // steps, not pictures: a screen with 144 of them a second shows the same five seconds
    if (running) {
      rest = Math.min(rest + (last ? now - last : 16), 90); last = now;
      for (; rest >= 1000 / FPS; rest -= 1000 / FPS) { advance(); ran++; if (step === moment + 42 && step - kept > 9 * FPS) keep(); }
    } else last = 0;
    const m = past[past.length - 1];
    if (!running || ran) {
      paint(canvas, m, null);
      clip.at = (clip.at + ran) % (clip.moments.length + 40);
      paint(small, clip.moments[Math.min(clip.at, clip.moments.length - 1)], clip);
      line.style.transform = `scaleX(${Math.min(1, clip.at / clip.moments.length)})`;
    }
    if (running) beat = requestAnimationFrame(frame);
  };
  const go = () => { if (!beat) beat = requestAnimationFrame(frame); };
  const hold = on => { held = on; scene.classList.toggle('held', held); pause.setAttribute('aria-label', held ? pause.dataset.play : pause.dataset.pause); go(); };

  /* ---------- the clip ---------- */
  const keep = () => { clip = take(); kept = step; scene.classList.remove('snap'); void scene.offsetWidth; scene.classList.add('snap'); };
  const press = () => { if (held && !still) hold(false); keep(); go(); told.textContent = say.saved.replace('{s}', Math.round(clip.moments.length / FPS)); };
  $('.press').addEventListener('click', press);
  addEventListener('keydown', e => { if (e.code === 'KeyM' && e.altKey && (e.ctrlKey || e.metaKey) && !e.repeat && seen) { e.preventDefault(); press(); } }); // the real shortcut works here, too
  pause.hidden = false;
  pause.addEventListener('click', () => hold(!held));

  /* ---------- begin ---------- */
  new IntersectionObserver(es => { seen = es.at(-1).isIntersecting; go(); }, { threshold: .1 }).observe(scene);
  document.addEventListener('visibilitychange', go);
  new ResizeObserver(go).observe(canvas);
  grow(3000);
  while (!(step === moment + 30) && step < 3000) advance(); // it has been running for a while: the clip shows a good moment
  clip = take(); kept = step;
  for (let n = 0; n < 90; n++) advance();
  hold(still);
  pictures.then(() => { scene.classList.add('kept'); go(); });

  /* ---------- on the page for gamers: the visitor plays ---------- */
  function play() {
    const pitch = $('.pitch'), start = $('.start'), head = start.querySelector('b'), hint = start.querySelector('span'), tape = $('.tape canvas'), score = $('.score b'), hearts = [...scene.querySelectorAll('.score i')];
    const told = $('output'), clips = $('.clips'), press = $('.snap-now'), number = new Intl.NumberFormat(document.documentElement.lang);
    let state = 'waits', best = 0, count = 0, last = 0, rest = 0, seen = false, beat = 0, turn = 0, began = 0, ripe = false, wide = 0, kept = []; // state: waits, plays, rests, over
    const tell = text => { if (told.textContent !== text) told.textContent = text; };
    const cover = (title, line) => { head.textContent = title; hint.textContent = line; start.hidden = false; };

    const strip = () => { // the last seconds as a tape: gold is a star, red is a rock
      const [w, h, k] = fit(tape, tape), c = tape.getContext('2d'); if (!w) return;
      c.setTransform(k, 0, 0, k, 0, 0); c.clearRect(0, 0, w, h);
      const at = s => w - (step - s) / KEEP * w, full = Math.min(past.length, KEEP) / KEEP * w;
      const violet = c.createLinearGradient(w - full, 0, w, 0); violet.addColorStop(0, 'rgba(124,77,255,.28)'); violet.addColorStop(1, '#7c4dff');
      c.fillStyle = violet; c.fillRect(w - full, 0, full, h);
      c.fillStyle = 'rgba(255,255,255,.16)'; for (let s = step - step % 30; at(s) > w - full; s -= 30) c.fillRect(at(s), h - (s % 60 ? 7 : 12), 1.5, h);
      for (const t of words) if (t.from > step - KEEP) {
        const rock = t.text === say.ouch, x = at(t.from);
        if (t.big) { c.fillStyle = '#ffd86b'; star(c, x, h * .42, h * .27, 0); c.fill(); }
        else { c.fillStyle = rock ? '#ff4a35' : '#ffd86b'; c.beginPath(); c.arc(x, rock ? h * .42 : h * .72, rock ? 5 : 2.6, 0, 7); c.fill(); }
      }
      c.fillStyle = '#ff4a35'; c.fillRect(w - 4, 0, 4, h);
    };
    const replay = (one, ran) => { one.at = (one.at + ran) % (one.moments.length + 30); paint(one.canvas, one.moments[Math.min(one.at, one.moments.length - 1)], one); };

    const frame = now => {
      beat = 0;
      const visible = seen && !document.hidden, moves = visible && (state === 'plays' || state === 'waits' && !still);
      let ran = 0;
      if (visible) {
        rest = Math.min(rest + (last ? now - last : 16), 90); last = now;
        for (; rest >= 1000 / FPS; rest -= 1000 / FPS) { ran++; if (moves) { advance(); if (visitor) pace = Math.min(1.55, 1 + (step - began) / FPS / 110); } }
      } else last = 0;
      if (canvas.clientWidth !== wide) { wide = canvas.clientWidth; turn = 0; }
      if (ran || !visible) {
        if (moves || !visible || turn < 2) { paint(canvas, past[past.length - 1], null); strip(); turn++; }
        if (!still || state !== 'plays') kept.forEach((one, n) => { if (n === kept.length - 1 || state !== 'plays') replay(one, ran); }); // while somebody plays only the newest clip moves
      }
      if (state === 'plays') {
        score.textContent = number.format(points); hearts.forEach((h, n) => h.classList.toggle('gone', n >= lives));
        if (step === moment + 1) { ripe = true; press.classList.add('ripe'); tell(say.now); }
        if (ripe && step > moment + KEEP) calm(say.keeps); // it has left the tape
        if (lives < 1 && !hurt && !air) end();
      }
      if (visible && (moves || kept.length)) beat = requestAnimationFrame(frame);
    };
    const go = () => { if (!beat) beat = requestAnimationFrame(frame); };
    const calm = text => { ripe = false; press.classList.remove('ripe'); tell(text); };

    const begin = () => {
      if (state !== 'rests') { // a new game goes on where the land is, without a rock right in front
        for (const t of things) if (t.x > way - 60 && t.x < way + 620) t.rock ? t.done = true : t.taken = -1;
        points = 0; lives = 3; pace = 1; hurt = 0; words.length = 0; moment = -1e9; began = step; visitor = true;
        for (let n = things.length - 1; n >= 0; n--) if (things[n].x > way - 60 && things[n].x < way + 620) things.splice(n, 1);
        past.length = 0; past.push({ step, way, y, air, hurt }); // the tape begins empty: this is the visitor's
      }
      state = 'plays'; scene.classList.add('on'); start.hidden = true; calm(say.keeps); last = 0; go();
    };
    const pause = () => { if (state !== 'plays') return; state = 'rests'; scene.classList.remove('on'); cover(say.go, say.how); go(); };
    const end = () => {
      state = 'over'; scene.classList.remove('on'); best = Math.max(best, points);
      cover(say.again, say.points.replace('{p}', number.format(points)) + (best > points ? ' ' + say.best.replace('{p}', number.format(best)) : ''));
      calm(say.late); press.classList.add('ripe'); go();
    };
    const snap = () => {
      if (state === 'waits') { begin(); return; }
      if (past.length < FPS) return;
      const one = take(), seconds = Math.max(1, Math.round(one.moments.length / FPS)), card = document.createElement('figure');
      one.canvas = document.createElement('canvas'); one.canvas.setAttribute('aria-hidden', 'true');
      const name = document.createElement('figcaption'); name.textContent = say.clip.replace('{n}', ++count).replace('{s}', seconds);
      card.append(one.canvas, name); clips.prepend(card); kept.push(one);
      if (kept.length > 3) { kept.shift(); clips.lastElementChild.remove(); }
      scene.classList.remove('snap'); void scene.offsetWidth; scene.classList.add('snap');
      calm(say.saved.replace('{n}', count).replace('{s}', seconds) + (state === 'plays' ? ' ' + say.runs : '')); go();
    };

    const mine = e => scene.contains(e.target) || e.target === document.body;
    const leap = e => e.code === 'Space' || e.code === 'ArrowUp' || e.code === 'KeyW';
    start.addEventListener('click', begin);
    pitch.addEventListener('pointerdown', e => { if (state === 'plays' && e.button === 0) jump(); });
    press.addEventListener('click', snap);
    addEventListener('keydown', e => {
      if (e.code === 'KeyM' && e.altKey && (e.ctrlKey || e.metaKey)) { if (!e.repeat && seen) { e.preventDefault(); snap(); } return; } // the real shortcut works here, too
      if (state !== 'plays' || !mine(e) || e.ctrlKey || e.altKey || e.metaKey) return;
      if (leap(e)) { e.preventDefault(); if (!e.repeat) jump(); } else if (e.code === 'Escape') { pause(); start.focus(); }
    });
    addEventListener('keyup', e => { if (state === 'plays' && mine(e) && e.code === 'Space') e.preventDefault(); }); // otherwise the button that has the focus would be pressed
    addEventListener('blur', pause);
    document.addEventListener('visibilitychange', () => { if (document.hidden) pause(); go(); });
    new IntersectionObserver(es => { seen = es.at(-1).isIntersecting; if (!seen) pause(); go(); }, { threshold: .15 }).observe(pitch);
    new ResizeObserver(go).observe(canvas);
    grow(3000);
    while (step < 420) advance();
    pictures.then(() => { turn = 0; scene.classList.add('ready'); go(); });
  }
});
