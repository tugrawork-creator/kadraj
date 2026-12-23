/* kadraj.space: all pages, Turkish and English */
document.documentElement.classList.add('js'); // without this file nothing waits to be revealed
/* The visitor's system decides which download comes first. A phone can send the page to the computer, see below. */
const os = /Windows NT/.test(navigator.userAgent) ? 'win' : /Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints < 2 ? 'mac' : ''; // an iPad calls itself a Mac
const phone = !os && /Android|iPhone|iPad|iPod|Macintosh/.test(navigator.userAgent);
if (os || phone) document.documentElement.dataset.os = os || 'phone';

addEventListener('DOMContentLoaded', () => {
  const $ = id => document.getElementById(id);
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ---- films: play while they are on screen, stay still if the visitor paused them ---- */
  const still = reduce || navigator.connection?.saveData === true;
  const film = (box, take, button) => {
    let held = still;
    const play = () => take.play().catch(() => {});
    const sync = () => {
      box.classList.toggle('paused', take.paused);
      button.setAttribute('aria-label', take.paused ? button.dataset.play : button.dataset.pause);
    };
    take.addEventListener('playing', () => box.classList.add('on'), { once: true }); // until then the still is shown
    take.addEventListener('play', sync);
    take.addEventListener('pause', sync);
    button.hidden = false;
    button.addEventListener('click', () => { held = !take.paused; held ? take.pause() : play(); });
    sync();
    /* the page itself comes first, then the films */
    const watch = () => new IntersectionObserver(es => { if (!es.at(-1).isIntersecting) take.pause(); else if (!held) play(); }, { threshold: .15 }).observe(box);
    document.readyState === 'complete' ? watch() : addEventListener('load', watch);
  };
  const stage = $('stage');
  if (stage) film(stage, stage.querySelector(os === 'win' ? 'video.s-win' : 'video.s-mac'), $('pp')); // the other one is never loaded
  document.querySelectorAll('[data-loop]').forEach(box => film(box, box.querySelector('video'), box.querySelector('.pp')));

  /* ---- the stack of cards: how high each of them is ---- */
  const high = new ResizeObserver(all => all.forEach(e => e.target.style.setProperty('--h', e.target.offsetHeight + 'px')));
  document.querySelectorAll('.card').forEach(c => high.observe(c));

  /* ---- the menu ---- */
  const nav = document.querySelector('body > nav'), drops = [...document.querySelectorAll('.drop')], burger = nav?.querySelector('.burger');
  const wide = matchMedia('(min-width: 861px)'), mouse = matchMedia('(hover: hover)');
  const shut = but => drops.forEach(d => { if (d !== but) d.open = false; });
  drops.forEach(d => {
    let later;
    d.addEventListener('toggle', () => { if (d.open && wide.matches) shut(d); });
    d.addEventListener('pointerenter', e => { if (wide.matches && mouse.matches && e.pointerType === 'mouse') { clearTimeout(later); d.open = true; } });
    d.addEventListener('pointerleave', e => { if (wide.matches && mouse.matches && e.pointerType === 'mouse') later = setTimeout(() => { d.open = false; }, 220); });
    d.querySelector('summary').addEventListener('click', e => { if (wide.matches && mouse.matches && e.detail) e.preventDefault(); }); // the mouse has opened it already
  });
  const menu = open => { nav.classList.toggle('open', open); burger.setAttribute('aria-expanded', open); if (!open) shut(); };
  burger?.addEventListener('click', () => menu(!nav.classList.contains('open')));
  addEventListener('click', e => { if (!nav?.contains(e.target) || e.target.closest('.panel a, .link')) { shut(); if (nav?.classList.contains('open')) menu(false); } });
  addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    const open = drops.find(d => d.open);
    if (open) { open.open = false; open.querySelector('summary').focus(); } else if (nav?.classList.contains('open')) { menu(false); burger.focus(); }
  });

  /* ---- the film set: the picture moves in the way Kadraj zooms ---- */
  const hero = $('set');
  if (hero) {
    const view = hero.querySelector('.view'), set = hero.querySelector('.set'), frame = hero.querySelector('.frame');
    const hold = hero.querySelector('.hold'), front = hero.querySelector('.front'), steps = [...hero.querySelectorAll('.go')];
    const places = [null, [.10, .185, .395, .665], [.335, .145, .64, .67], [.615, .255, .945, .70]]; // left, top, right, bottom in parts of the picture
    const between = (v, a, b) => Math.min(Math.max(v, a), b), STAY = [2600, 4600, 4600, 4600];
    let at = 0, timer, held = still, seen = true;
    const place = () => {
      const w = view.clientWidth, h = view.clientHeight, W = set.offsetWidth, H = set.offsetHeight, phone = w <= 860;
      let z = 1, x = (w - W) / 2, y = (h - H) * (phone ? 0 : .6);
      if (at) {
        const [a, b, c, d] = places[at], pw = (c - a) * W, ph = (d - b) * H, room = phone ? h * .8 : h * .63;
        z = phone ? Math.min(w * .84 / pw, room / ph) : between(Math.min(w * .52 / pw, room / ph), 1.05, 1.7);
        x = between(w * (phone ? .5 : [0, .6, .56, .54][at]) - (a + c) / 2 * W * z, w - W * z, 0);
        y = between((phone ? h * .47 : 92 + ph * z / 2) - (b + d) / 2 * H * z, h - H * z, 0);
        const m = phone ? 10 : 18, s = (k, v) => frame.style.setProperty(k, v + 'px');
        const top = Math.max(y + b * H * z - m, phone ? 78 : 88), end = y + d * H * z + m;
        s('--fx', x + a * W * z - m); s('--fy', top); s('--fw', pw * z + 2 * m);
        s('--fh', (phone ? end : Math.min(end, front.offsetTop - 14)) - top); // the words stay free
      }
      set.style.setProperty('--z', z); set.style.setProperty('--tx', x + 'px'); set.style.setProperty('--ty', y + 'px');
    };
    const show = n => {
      at = n; hero.dataset.at = n; place(); clearTimeout(timer);
      const run = !held && seen && !document.hidden;
      steps.forEach(b => { const on = +b.dataset.at === n; b.setAttribute('aria-pressed', on); b.style.setProperty('--stay', STAY[n] + 'ms'); b.classList.toggle('run', on && run); });
      if (run) timer = setTimeout(show, STAY[n], (n + 1) % 4);
    };
    const keep = on => { held = on; hero.classList.toggle('held', held); hold.setAttribute('aria-label', held ? hold.dataset.play : hold.dataset.pause); };
    hold.addEventListener('click', () => { keep(!held); show(held ? at : (at + 1) % 4); });
    steps.forEach(b => b.addEventListener('click', () => { keep(true); show(at === +b.dataset.at ? 0 : +b.dataset.at); }));
    keep(still);
    hero.classList.add('still'); place(); hero.classList.add('ready');
    requestAnimationFrame(() => requestAnimationFrame(() => hero.classList.remove('still')));
    new ResizeObserver(() => { hero.classList.add('still'); place(); requestAnimationFrame(() => hero.classList.remove('still')); }).observe(view);
    new IntersectionObserver(es => { const now = es.at(-1).intersectionRatio > .35; if (now !== seen) { seen = now; show(at); } }, { threshold: [0, .35, .7] }).observe(hero);
    document.addEventListener('visibilitychange', () => show(at));
    const picture = set.querySelector('img');
    picture.complete ? show(0) : picture.addEventListener('load', () => show(0), { once: true });
  }

  /* ---- what shall Claude do? ---- */
  const ask = $('ask');
  if (ask) {
    const wishes = [...ask.querySelectorAll('li')];
    let turn, touched = still;
    const choose = n => { ask.dataset.now = n; wishes.forEach((li, i) => { li.classList.toggle('on', i === n); li.firstElementChild.setAttribute('aria-expanded', i === n); }); };
    wishes.forEach((li, i) => li.firstElementChild.addEventListener('click', () => { touched = true; clearInterval(turn); choose(i); }));
    choose(0);
    new IntersectionObserver(es => { // shows all four once, until somebody chooses
      clearInterval(turn);
      if (es.at(-1).isIntersecting && !touched) turn = setInterval(() => { const n = +ask.dataset.now + 1; if (n > 3) { touched = true; clearInterval(turn); choose(0); } else choose(n); }, 4200);
    }, { threshold: .5 }).observe(ask);
  }

  /* ---- the last seconds: press the key ---- */
  const buffer = $('buffer');
  if (buffer) {
    const out = buffer.querySelector('output'), clips = buffer.querySelector('.clips'), sizes = [...buffer.querySelectorAll('[data-s]')];
    let seconds = 30, count = 0;
    const set = b => {
      seconds = +b.dataset.s; sizes.forEach(s => s.setAttribute('aria-pressed', s === b));
      buffer.querySelector('.keep').style.setProperty('--k', b.dataset.w); out.textContent = (count ? buffer.dataset.again : buffer.dataset.keeps).replace('{s}', b.textContent);
    };
    sizes.forEach(b => b.addEventListener('click', () => set(b)));
    set(sizes[1]);
    let growing, reach = 0; // on Windows, pressed again right away, the same clip reaches back twice as far
    const saved = () => { growing = clearTimeout(growing); set(sizes.find(s => +s.dataset.s === seconds)); out.textContent = buffer.dataset.saved.replace('{n}', count); };
    sizes.forEach(b => b.addEventListener('click', () => { growing = clearTimeout(growing); }));
    const snap = () => {
      buffer.classList.remove('snap'); void buffer.offsetWidth; buffer.classList.add('snap');
      const grows = document.documentElement.dataset.os !== 'mac', say = (text, b) => text.replace('{n}', count).replace('{s}', b.textContent);
      reach = growing ? Math.min(reach * 2, seconds * 4, 120) : seconds;
      if (!growing) { count++; clips.append(document.createElement('b')); while (clips.children.length > 4) clips.firstChild.remove(); }
      const size = sizes.find(s => +s.dataset.s === reach);
      clips.lastChild.textContent = say(buffer.dataset.clip, size);
      if (!grows) return saved();
      buffer.querySelector('.keep').style.setProperty('--k', size.dataset.w);
      out.textContent = say(reach < Math.min(seconds * 4, 120) ? buffer.dataset.more : buffer.dataset.most, size);
      clearTimeout(growing); growing = setTimeout(saved, 2500);
    };
    buffer.querySelector('.snap-now').addEventListener('click', snap);
    addEventListener('keydown', e => { if (e.code === 'KeyM' && e.altKey && (e.ctrlKey || e.metaKey) && !e.repeat) { e.preventDefault(); snap(); } }); // the real shortcut works here, too
  }

  /* ---- the directed film: where it is, and a way to each of its moments ---- */
  document.querySelectorAll('.directed').forEach(box => {
    const take = box.querySelector('video'), cues = [...box.querySelectorAll('.cues button')], track = box.querySelector('.track');
    const long = () => take.duration || 24;
    const show = () => {
      const t = take.currentTime;
      box.style.setProperty('--t', t / long());
      cues.forEach(b => b.classList.toggle('now', t >= b.dataset.a && t < b.dataset.b));
      if (!take.paused) requestAnimationFrame(show);
    };
    const go = t => { take.currentTime = t; take.play().catch(() => {}); };
    ['play', 'seeked'].forEach(e => take.addEventListener(e, show));
    cues.forEach(b => b.addEventListener('click', () => go(+b.dataset.from)));
    track.addEventListener('click', e => { const { left, width } = track.getBoundingClientRect(); go((e.clientX - left) / width * long()); });
  });

  /* ---- one moment, two pictures: the line between them follows the mouse, the finger or the arrow keys ---- */
  document.querySelectorAll('.both').forEach(box => {
    const line = box.querySelector('input');
    const show = () => box.style.setProperty('--x', line.value + '%');
    const follow = e => {
      const { left, width } = box.getBoundingClientRect();
      line.value = (e.clientX - left) / width * 100;
      show();
    };
    line.addEventListener('input', show);
    box.addEventListener('pointerdown', e => { if (!e.button) { box.setPointerCapture(e.pointerId); follow(e); } });
    box.addEventListener('pointermove', e => { if (box.hasPointerCapture(e.pointerId)) follow(e); });
    show();
  });

  /* ---- presses are counted like visits, without anything about who it was: see the privacy page ---- */
  const count = (name, data) => window.va?.('event', { name, data });

  /* ---- the button in the menu ---- */
  const download = os && document.querySelector('.get.' + os);
  if (download && $('get')) { $('get').href = download.href; $('get').download = ''; }

  /* ---- on a phone: the address goes to the computer, the files wait behind a second button ---- */
  const turkish = document.documentElement.lang === 'tr';
  if (phone) {
    const [send, copied, anyway, bar] = turkish ? ['Bilgisayarıma gönder', 'Bağlantı kopyalandı', 'Dosyayı yine de indir', 'Gönder'] : ['Send to my computer', 'Link copied', 'Download it here anyway', 'Send'];
    const address = location.origin + location.pathname;
    const give = async button => {
      count('Send to computer');
      try {
        if (navigator.share) await navigator.share({ title: document.title, url: address });
        else {
          await navigator.clipboard.writeText(address);
          const before = button.textContent;
          button.textContent = copied;
          setTimeout(() => { button.textContent = before; }, 2400);
        }
      } catch { /* closed again, or not allowed */ }
    };
    document.querySelectorAll('.cta').forEach(box => {
      if (!box.querySelector('.get')) return;
      const first = document.createElement('button'), second = document.createElement('button');
      first.type = second.type = 'button';
      first.className = 'btn get send';
      first.textContent = send;
      first.addEventListener('click', () => give(first));
      second.className = 'anyway';
      second.textContent = anyway;
      second.addEventListener('click', () => { delete document.documentElement.dataset.os; document.querySelectorAll('.anyway').forEach(b => b.remove()); });
      box.prepend(first);
      box.append(second);
    });
    if ($('get')) {
      $('get').textContent = bar;
      $('get').setAttribute('aria-label', send);
      $('get').setAttribute('role', 'button');
      $('get').addEventListener('click', e => { e.preventDefault(); give($('get')); });
    }
  }

  /* ---- after the click on a download: how to get past the warning of the first start ---- */
  const firstStart = turkish ? {
    mac: ['Kadraj iniyor. İlk açılış üç adım:', [
      'Zip\'i aç, Kadraj\'ı Uygulamalar klasörüne taşı ve aç.',
      'macOS “Açılmadı” diyecek. “Çöp Sepeti\'ne Taşı”ya değil, <b>Bitti</b>\'ye bas.',
      'Sistem Ayarları › Gizlilik ve Güvenlik\'te en alta in, <b>Yine de Aç</b>\'a bas. İkinci uyarıda da aynısını seç ve Mac parolanı gir.'],
      'Uyarı, Kadraj Apple\'a onaylatılmadığı için çıkar; dosyada bir şey bulunduğu anlamına gelmez. Her yeni sürümde bir kez yinelenir.'],
    win: ['Kadraj iniyor. İlk açılış üç adım:', [
      'Zip\'i aç, içindeki <b>Kadraj.exe</b>\'yi çalıştır.',
      'Windows bilgisayarını koruduğunu söylerse <b>Ek bilgi</b>\'ye, sonra <b>Yine de çalıştır</b>\'a bas.',
      '<b>Kur</b>\'a bas. Kurmadan da kullanabilirsin.'],
      'Uyarı, Kadraj paralı bir sertifikayla imzalı olmadığı için çıkar; dosyada bir şey bulunduğu anlamına gelmez.'],
    check: ['/blog/sha-256-dogrulama', 'Dosyayı kendin doğrula'], close: 'Tamam',
  } : {
    mac: ['Kadraj is downloading. The first start takes three steps:', [
      'Open the zip, move Kadraj to your Applications folder and open it.',
      'macOS says “Not Opened”. Don’t click “Move to Trash”, click <b>Done</b>.',
      'In System Settings › Privacy &amp; Security, scroll to the bottom and click <b>Open Anyway</b>. Choose the same in the second warning and enter your Mac password.'],
      'You see the warning because Kadraj isn’t notarized by Apple. It doesn’t mean that anything was found in the file. It comes once with every new version.'],
    win: ['Kadraj is downloading. The first start takes three steps:', [
      'Open the zip and start the <b>Kadraj.exe</b> inside.',
      'If Windows says that it protected your PC, click <b>More info</b>, then <b>Run anyway</b>.',
      'Click <b>Install</b>. You can use Kadraj without installing it, too.'],
      'You see the warning because Kadraj isn’t signed with a paid certificate. It doesn’t mean that anything was found in the file.'],
    check: ['/en/blog/verify-download-sha-256', 'Check the file yourself'], close: 'Got it',
  };
  const tell = system => {
    if (document.querySelector('.first-start[open]')) return; // two clicks, one answer
    const [title, steps, why] = firstStart[system], box = document.createElement('dialog');
    box.className = 'first-start';
    box.setAttribute('aria-labelledby', 'first-start');
    box.innerHTML = `<h2 id="first-start">${title}</h2><ol>${steps.map(s => `<li>${s}</li>`).join('')}</ol>` +
      `<p>${why} <a href="${firstStart.check[0]}">${firstStart.check[1]}</a></p><form method="dialog"><button class="btn primary" autofocus>${firstStart.close}</button></form>`;
    box.addEventListener('click', e => { if (e.target === box) box.close(); }); // beside it
    box.addEventListener('close', () => box.remove());
    document.body.append(box);
    box.showModal();
  };
  document.querySelectorAll('a[href*="/releases/latest/download/Kadraj-"]').forEach(a => a.addEventListener('click', e => {
    const system = a.href.includes('-macos-') ? 'mac' : 'win';
    count('Download', { system });
    if (!e.ctrlKey && !e.metaKey && !e.shiftKey) setTimeout(tell, 400, system); // the download itself comes first
  }));

  /* ---- how to install: one system at a time ---- */
  const tabs = [...document.querySelectorAll('[role=tab]')];
  const choose = chosen => tabs.forEach(tab => {
    tab.setAttribute('aria-selected', tab === chosen);
    tab.tabIndex = tab === chosen ? 0 : -1;
    $(tab.getAttribute('aria-controls')).hidden = tab !== chosen;
  });
  tabs.forEach((tab, i) => {
    tab.addEventListener('click', () => choose(tab));
    tab.addEventListener('keydown', e => {
      if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
      const next = tabs[(i + 1) % tabs.length];
      choose(next);
      next.focus();
    });
  });
  if (tabs.length) choose($('tab-' + os) || tabs[0]);

  /* ---- swatches on the backgrounds tile ---- */
  const mesh = (a, b, c, d, base) =>
    `radial-gradient(70% 80% at 12% 16%, ${a}, transparent 62%),radial-gradient(60% 70% at 88% 12%, ${b}, transparent 60%),` +
    `radial-gradient(70% 80% at 84% 88%, ${c}, transparent 62%),radial-gradient(60% 70% at 10% 92%, ${d}, transparent 60%),${base}`;
  const swatches = $('swatches');
  if (swatches) [ mesh('#2ec5ff','#ff3d9a','#7b3dff','#2b4dff','#5a3df0'), mesh('#ffb347','#ff5f7e','#8a3dff','#ff8a3d','#ff7a59'),
    mesh('#ffe45c','#00c2ff','#2f6bff','#2fe08f','#19c3b1'), mesh('#00d4ff','#7a3dff','#ff2d95','#1f3dff','#3a3dff'),
    mesh('#ffe45c','#ff8a1f','#ff4d5e','#ffb347','#ffa033'), mesh('#ff6ad5','#a35bff','#3d1fcf','#ff9a8b','#9a3de0'),
    mesh('#cfe6ff','#f1ddff','#ffd9ec','#dff5ee','#eef0fb'), mesh('#0b4f8a','#0c8f86','#1a2fb0','#061a3a','#06203f'),
    mesh('#ffd1e8','#d6e4ff','#e7d6ff','#fff0cf','#f4e9ff'), mesh('#8affc1','#7ad7ff','#ffb3e6','#fff3a3','#b9e6ff'),
    mesh('#3a1fd0','#e0267d','#0a9bd1','#1b1466','#1a1050'), mesh('#ff6b3d','#5a0f0f','#d98a1f','#2a0808','#3a0d0d'),
    'linear-gradient(135deg,#5ad1e6,#1f6fd1)', 'linear-gradient(135deg,#ff7a8a,#ffc3a0)',
  ].forEach(bg => { const b = document.createElement('b'); b.style.background = bg; swatches.appendChild(b); });

  /* ---- reveal on scroll ---- */
  const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: .12 });
  document.querySelectorAll('.reveal').forEach((el, i) => { el.style.transitionDelay = (i % 3) * 70 + 'ms'; io.observe(el); });
});
