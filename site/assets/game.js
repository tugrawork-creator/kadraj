/* kadraj.space, home page: a small game whose last seconds can be kept, the way Kadraj does it with real ones.
   Nothing is filmed: the last twelve seconds are remembered as numbers, and a clip draws them again. */
addEventListener('DOMContentLoaded', () => {
  const hero = document.getElementById('play');
  const canvas = hero?.querySelector('canvas'), ctx = canvas?.getContext('2d');
  if (!ctx) return;
  const $ = s => hero.querySelector(s), say = hero.dataset;
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches || navigator.connection?.saveData === true;
  const FPS = 60, KEEP = 5 * FPS, MEMORY = 12 * FPS, SPEED = 330 / FPS;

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
  let step = 0, way = 0, y = 0, fall = 0, air = 0, hurt = 0, score = 0, face = 'calm', faceUntil = 0, moment = -1e9, played = false, rows = {};
  const words = []; // what is written into the picture: when, where, what
  const write = (text, x, high, big) => words.push({ from: step, text, x, high, big });
  const look = (name, steps) => { face = name; faceUntil = step + steps; };
  const jump = () => { if (air < 2 && !hurt) { fall = air ? 9.6 : 12.4; air++; } };
  const advance = () => {
    step++;
    way += SPEED * (hurt ? .35 : 1); grow(way + 2600);
    if (!played && !hurt) { // without a visitor it plays by itself, and not perfectly
      const next = things.find(t => t.rock && !t.done && t.x > way);
      if (next && !air && next.x - way < 78 + 14 * Math.sin(next.x)) jump();
      else if (next && air === 1 && fall < -1 && things.some(t => t.star && !t.taken && t.y > 160 && Math.abs(t.x - way - 60) < 40)) jump();
    }
    if (air) { y += fall; fall -= .62; if (y <= 0) { y = 0; fall = 0; air = 0; } }
    if (hurt) hurt--;
    for (const t of things) {
      const d = t.x - way;
      if (d > 80 || d < -80) continue;
      if (t.rock && !t.done && Math.abs(d) < t.w / 2 + 12 && y < t.h - 8) { t.done = true; hurt = 40; fall = 5; air = 2; look('oh', 60); write(say.ouch, t.x, 120); }
      if (t.star && !t.taken && Math.hypot(d, t.y - y - 26) < 46) {
        t.taken = step; score += 10; rows[t.row] = (rows[t.row] || 0) + 1;
        write('+10', t.x, t.y + 24);
        if (rows[t.row] === t.all) { score += 250; moment = step; write('+250', t.x + 40, 260, true); look('oh', 110); hero.classList.add('now'); }
        else look('talk', 24);
      }
    }
    if (step - moment > 5 * FPS) hero.classList.remove('now');
    past.push({ step, way, y, air, hurt, score });
    if (past.length > MEMORY) past.shift();
    if (step % 120 === 0) while (things[0] && things[0].x < way - 5000) things.shift();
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
    const phone = w < 700 && !clip, unit = clip ? h / 560 : Math.max(.62, Math.min(1.25, h / 820)), wide = Math.max(w, h * 16 / 9), high = wide * 9 / 16;
    const base = h * (clip ? .82 : w > 860 && h < 800 ? .735 : .775), at = w * (clip ? .30 : phone ? .24 : w < 861 ? .30 : .46), shift = m.way;
    if (sky.complete && sky.naturalWidth) c.drawImage(sky, (w - wide) / 2, (h - high) * .5, wide, high);
    for (const { image, top, pace } of hills) {
      if (!image.complete || !image.naturalWidth) continue;
      const s = high * 2 / 1.0, W = s * 16 / 9, H = W * image.naturalHeight / image.naturalWidth; // a round is two pictures wide
      let x = -((shift * pace * unit) % W);
      const y0 = (h - high) * .5 + top * high + (clip ? 0 : -high * .035);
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
    c.save(); c.translate(at, floor(m.way)); c.scale(unit * (clip ? 1.25 : 1.12), unit * (clip ? 1.25 : 1.12));
    c.fillStyle = 'rgba(8,5,24,.34)'; c.beginPath(); c.ellipse(0, 2, 30 - Math.min(m.y / 9, 14), 4, 0, 0, 7); c.fill();
    fox(c, m); c.restore();
    c.textAlign = 'center';
    for (const t of said) {
      const age = m.step - t.from; if (age < 0 || age > (t.big ? 80 : 45)) continue;
      const p = age / (t.big ? 80 : 45), size = (t.big ? 46 : 24) * unit * (clip ? 1.3 : 1) * Math.min(1, .6 + age / 12);
      c.globalAlpha = p > .7 ? (1 - p) / .3 : 1; c.font = `800 ${size}px Manrope,sans-serif`; c.lineWidth = size / 5; c.lineJoin = 'round'; c.strokeStyle = 'rgba(30,16,60,.7)'; c.fillStyle = '#ffd86b';
      const X = place(t.x), Y = base - (t.high + 44 * p) * unit; c.strokeText(t.text, X, Y); c.fillText(t.text, X, Y); c.globalAlpha = 1;
    }
  };

  /* ---------- on the screen ---------- */
  const fit = (c, box) => { const k = Math.min(devicePixelRatio || 1, 1.75), W = box.clientWidth, H = box.clientHeight, w = Math.round(W * k), h = Math.round(H * k); if (c.width !== w || c.height !== h) { c.width = w; c.height = h; } return [W, H, k]; };
  const paint = (c, box, m, clip) => { const [w, h, k] = fit(c, box); if (!w) return; const x = c.getContext('2d'); x.setTransform(k, 0, 0, k, 0, 0); draw(x, w, h, m, clip); };
  const faces = [...hero.querySelectorAll('.fox img')], tape = $('.tape i'), clock = $('.clock'), list = $('.clips'), told = $('output'), pause = $('.hold');
  const clips = [];
  let shown = '', last = 0, rest = 0, seen = true, held = still, beat = 0;
  const frame = now => {
    beat = 0;
    const running = !held && seen && !document.hidden;
    let ran = 0; // steps, not pictures: a screen with 144 of them a second shows the same five seconds
    if (running) {
      rest = Math.min(rest + (last ? now - last : 16), 90); last = now;
      for (; rest >= 1000 / FPS; rest -= 1000 / FPS) { advance(); ran++; }
    } else last = 0;
    const m = past[past.length - 1]; if (!m) return;
    if (running && !ran) { beat = requestAnimationFrame(frame); return; } // nothing has changed
    paint(canvas, canvas, m, null);
    const want = step < faceUntil ? face : step % 260 > 252 ? 'blink' : 'calm';
    if (want !== shown) { shown = want; faces.forEach(f => f.classList.toggle('on', f.dataset.face === want)); }
    { const s = Math.floor(step / FPS), text = `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; if (clock.textContent !== text) clock.textContent = text; tape.style.transform = `scaleX(${Math.min(1, past.length / KEEP)})`; }
    for (const k of clips) if (!k.canvas.hidden) { k.at = (k.at + ran) % (k.moments.length + 24); paint(k.canvas, k.canvas, k.moments[Math.min(k.at, k.moments.length - 1)], k); k.line.style.transform = `scaleX(${Math.min(1, k.at / k.moments.length)})`; }
    if (running) beat = requestAnimationFrame(frame);
  };
  const go = () => { if (!beat) beat = requestAnimationFrame(frame); };
  const hold = on => { held = on; hero.classList.toggle('held', held); pause.setAttribute('aria-label', held ? pause.dataset.play : pause.dataset.pause); go(); };

  /* ---------- the visitor plays ---------- */
  const start = () => { if (played) return; played = true; hero.classList.add('played'); score = 0; };
  const press = () => { if (held) hold(false); start(); jump(); };
  const field = $('.field');
  let pressed = false; // a finger that goes down may only want to scroll: until somebody plays, only a tap counts
  field.addEventListener('pointerdown', e => { pressed = e.button === 0 && !held && (played || e.pointerType === 'mouse'); if (pressed) press(); });
  field.addEventListener('click', () => { if (!pressed) press(); pressed = false; });
  field.addEventListener('keyup', e => { if (e.code === 'Space') e.preventDefault(); }); // or some browsers click as well
  field.addEventListener('keydown', e => { if (e.code === 'Enter') { e.preventDefault(); if (!e.repeat) press(); } });
  addEventListener('keydown', e => {
    if (e.code === 'KeyM' && e.altKey && (e.ctrlKey || e.metaKey) && !e.repeat && seen) { e.preventDefault(); keep(); return; } // the real shortcut works here, too
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    const on = document.activeElement, free = !on || on === document.body || on === field, here = seen && scrollY < innerHeight * .25;
    if ((e.code === 'Space' || e.code === 'ArrowUp') && here && free && (played || on === field)) { e.preventDefault(); if (!e.repeat) press(); }
    if (e.code === 'Escape' && played) { played = false; hero.classList.remove('played'); field.blur(); }
  });
  const back = e => { if (e.detail && played) field.focus({ preventScroll: true }); }; // clicked with the mouse: the keys belong to the game again
  pause.addEventListener('click', e => { hold(!held); back(e); });

  /* ---------- the clip ---------- */
  let count = 0;
  const keep = () => {
    if (!past.length) return;
    const moments = past.slice(-KEEP), seconds = Math.max(1, Math.round(moments.length / FPS)), li = document.createElement('li');
    li.innerHTML = '<canvas aria-hidden="true"></canvas><s aria-hidden="true"></s><b></b><span></span>';
    li.querySelector('b').textContent = say.clip.replace('{n}', ++count);
    li.querySelector('span').textContent = say.length.replace('{s}', seconds);
    const first = moments[0].way - 1200, end = moments[moments.length - 1].way + 1200;
    clips.unshift({ moments, things: things.filter(t => t.x > first && t.x < end), words: [...words], at: 0, canvas: li.firstChild, line: li.children[1], li });
    list.prepend(li);
    while (clips.length > 3) clips.pop().li.remove();
    told.textContent = say.saved.replace('{n}', count).replace('{s}', seconds);
    hero.classList.remove('snap', 'now'); void hero.offsetWidth; hero.classList.add('snap', 'kept');
    go();
  };
  $('.keep').addEventListener('click', e => { keep(); back(e); });

  /* ---------- begin ---------- */
  new IntersectionObserver(es => { seen = es.at(-1).isIntersecting; go(); }, { threshold: .12 }).observe(hero);
  document.addEventListener('visibilitychange', go);
  new ResizeObserver(go).observe(canvas);
  grow(3000); for (let n = 0; n < 150; n++) advance(); // it has been running for a moment already
  hold(still);
  Promise.all([sky, ...hills.map(l => l.image)].map(i => i.decode().catch(() => {}))).then(() => { hero.classList.add('ready'); go(); });
});
