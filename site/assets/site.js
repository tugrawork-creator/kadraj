/* kadraj.space: all pages, Turkish and English */
document.documentElement.classList.add('js'); // without this file everything is open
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
    take.addEventListener('play', () => { held = false; sync(); }); // also when one of its moments was chosen
    take.addEventListener('pause', sync);
    button.hidden = false;
    button.addEventListener('click', () => { held = !take.paused; held ? take.pause() : play(); });
    sync();
    /* the page itself comes first, then the films */
    const watch = () => new IntersectionObserver(es => { if (!es.at(-1).isIntersecting) take.pause(); else if (!held) play(); }, { threshold: .15 }).observe(box);
    document.readyState === 'complete' ? watch() : addEventListener('load', watch);
  };
  document.querySelectorAll('[data-loop]').forEach(box => film(box, box.querySelector('video'), box.querySelector('.pp')));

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

  /* ---- home page: on a Mac the games come last, for the eye (site.css), the Tab key and a screen reader ---- */
  if (os === 'mac') ['oyun', 'games', 'claude'].forEach(id => { const part = $(id); if (part?.parentElement.matches('.night')) part.parentElement.append(part); });

  /* ---- home page: five things, one frame ---- */
  const show = $('show');
  if (show) {
    const rows = [...show.querySelectorAll('li')];
    let turn, touched = still, now = 0;
    const open = n => {
      if (n === now) return;
      const title = rows[n]?.querySelector('button'), before = title?.getBoundingClientRect().top;
      now = n;
      rows.forEach((li, i) => { li.classList.toggle('on', i === n); li.querySelector('button').setAttribute('aria-expanded', i === n); });
      show.classList.remove('snap'); void show.offsetWidth; show.classList.add('snap');
      if (title && !wide.matches) scrollBy({ top: title.getBoundingClientRect().top - before, behavior: 'instant' }); // the one above has closed: the title stays under the finger
    };
    let aim;
    const mine = () => { touched = true; clearInterval(turn); };
    rows.forEach((li, i) => {
      li.addEventListener('click', e => { mine(); if (!e.target.closest('a')) open(i === now && !wide.matches && e.target.closest('button') ? -1 : i); });
      li.addEventListener('focusin', () => { mine(); if (wide.matches) open(i); });
      li.addEventListener('pointerenter', e => { if (e.pointerType === 'mouse' && wide.matches) { mine(); clearTimeout(aim); aim = setTimeout(open, 140, i); } }); // not while the mouse is only passing by
      li.addEventListener('pointerleave', () => clearTimeout(aim));
    });
    new IntersectionObserver(es => { // shows all five once, until somebody chooses
      clearInterval(turn);
      if (es.at(-1).isIntersecting && !touched && wide.matches) turn = setInterval(() => { if (now < rows.length - 1) open(now + 1); else { mine(); open(0); } }, 4200);
    }, { threshold: .6 }).observe(show);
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
    let beat;
    const show = () => {
      cancelAnimationFrame(beat);
      const t = take.currentTime;
      box.style.setProperty('--t', t / long());
      cues.forEach(b => b.classList.toggle('now', t >= b.dataset.a && t < b.dataset.b));
      if (!take.paused) beat = requestAnimationFrame(show);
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
  const place = a => a.id === 'get' ? 'menu' : a.closest('dialog') ? 'dialog' : a.closest('[id]')?.id || 'end'; // which button of the page works

  /* ---- the button in the menu ---- */
  const download = os && document.querySelector('.get.' + os);
  if (download && $('get')) { $('get').href = download.href; if (download.hasAttribute('download')) $('get').download = ''; }

  /* ---- on a phone: the address goes to the computer ---- */
  const turkish = document.documentElement.lang === 'tr';
  if (phone) {
    const [send, bar, title, hint, mail, copy, copied, close, text, whatsapp, other] = turkish
      ? ['Linki kendime gönder', 'Linki gönder', 'Linki kendine gönder.', 'Bilgisayarında aç, indirme düğmesi hemen karşında. Ya da bilgisayarındaki tarayıcıya şunu yaz:', 'E-postayla gönder', 'Linki kopyala', 'Kopyalandı, kendine yapıştır', 'Kapat', 'Bilgisayarda aç: Kadraj, ücretsiz ekran kaydı programı.', "WhatsApp'tan gönder", 'Başka bir uygulama']
      : ['Send me the link', 'Send the link', 'Send yourself the link.', 'Open it on your computer; the download button is right there. Or type this into the browser on your computer:', 'Send by email', 'Copy the link', 'Copied. Paste it to yourself', 'Close', 'Open this on your computer: Kadraj, a free screen recorder.', 'Send with WhatsApp', 'Another app'];
    const address = location.origin + location.pathname;
    const give = () => { // a list of our own: the browser inside another app often has no share sheet
      const box = document.createElement('dialog'), words = encodeURIComponent(`${text} ${address}`);
      box.className = 'first-start ways';
      box.setAttribute('aria-labelledby', 'ways');
      box.innerHTML = `<h2 id="ways">${title}</h2><p>${hint} <b>${turkish ? 'kadraj.space' : 'kadraj.space/en'}</b></p>` +
        `<a class="btn" data-way="whatsapp" href="https://wa.me/?text=${words}">${whatsapp}</a><a class="btn" data-way="mail" href="mailto:?subject=Kadraj&amp;body=${words}">${mail}</a>` +
        `<button class="btn" type="button" data-way="copy">${copy}</button>${navigator.share ? `<button class="btn" type="button" data-way="share">${other}</button>` : ''}` +
        `<form method="dialog"><button class="btn soft">${close}</button></form>`;
      box.addEventListener('click', async e => {
        if (e.target === box) { box.close(); return; }
        const button = e.target.closest('[data-way]'), way = button?.dataset.way;
        if (!way) return;
        count('Send to computer', { way });
        try {
          if (way === 'copy') { await navigator.clipboard.writeText(address); button.textContent = copied; }
          if (way === 'share') { await navigator.share({ title: 'Kadraj', text, url: address }); box.close(); }
        } catch { if (way === 'copy') button.textContent = address.replace('https://', ''); } // closed again, or not allowed
      });
      box.addEventListener('close', () => box.remove());
      document.body.append(box);
      box.showModal();
    };
    document.querySelectorAll('.cta').forEach(box => {
      if (!box.querySelector('.get')) return;
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'btn get send' + (box.querySelector('.get.wide') ? ' wide' : '');
      button.textContent = send;
      button.addEventListener('click', give);
      box.prepend(button);
    });
    if ($('get')) {
      $('get').textContent = bar;
      $('get').setAttribute('aria-label', send);
      $('get').setAttribute('role', 'button');
      $('get').addEventListener('click', e => { e.preventDefault(); give(); });
    }
  }

  /* ---- one red button at a time: the one in the menu is quiet while the page shows its own ---- */
  if ($('get')) {
    const seen = new Set(), red = [...document.querySelectorAll('.btn.get:not(#get)')];
    const quiet = () => nav.classList.toggle('quiet', seen.size > 0);
    red.forEach(b => { const r = b.getBoundingClientRect(); if (r.height && r.top < innerHeight && r.bottom > 0) seen.add(b); });
    quiet();
    const look = new IntersectionObserver(es => { es.forEach(e => e.isIntersecting ? seen.add(e.target) : seen.delete(e.target)); quiet(); });
    red.forEach(b => look.observe(b));
  }

  /* ---- after the click on a download: how to get past the warning of the first start ---- */
  const firstStart = turkish ? {
    mac: ['Kadraj iniyor. İlk açılış üç adım:', [
      'Zip\'i aç, Kadraj\'ı Uygulamalar klasörüne taşı ve aç.',
      'macOS “Açılmadı” diyecek. “Çöp Sepeti\'ne Taşı”ya değil, <b>Bitti</b>\'ye bas.',
      'Sistem Ayarları › Gizlilik ve Güvenlik\'te en alta in, <b>Yine de Aç</b>\'a bas. İkinci uyarıda da aynısını seç ve Mac parolanı gir. İlk kayıttan önce Ekran ve Sistem Sesi Kaydı iznini de ver, Kadraj\'ı yeniden başlat.'],
      'Uyarı, Kadraj Apple\'a onaylatılmadığı için çıkar; dosyada bir şey bulunduğu anlamına gelmez. Her yeni sürümde bir kez yinelenir.'],
    win: ['Kadraj iniyor. İlk açılış üç adım:', [
      'Zip\'i aç, içindeki <b>Kadraj.exe</b>\'yi çalıştır.',
      'Windows bilgisayarını koruduğunu söylerse <b>Ek bilgi</b>\'ye, sonra <b>Yine de çalıştır</b>\'a bas.',
      '<b>Kur</b>\'a bas. Kurmadan da kullanabilirsin.'],
      'Uyarı, bu dosya paralı bir sertifikayla imzalı olmadığı için çıkar; içinde bir şey bulunduğu anlamına gelmez. Windows dosyayı engellerse Kadraj\'ı <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">Microsoft Store\'dan</a> yükle.'],
    store: ['Kurulum dosyası iniyor. İnince aç.', [
      'Tarayıcının indirilenler listesinde <b>Kadraj Installer.exe</b>\'ye tıkla.',
      'Kadraj Microsoft Store\'dan kurulur. Store açılırsa <b>Yükle</b>\'ye bas.',
      'Kadraj\'da <b>Yeni Kayıt</b>\'a bas, <b>Oyun</b>\'u ve <b>Yalnızca son saniyeler</b>\'i seç, <b>Son Anları Sakla</b>\'ya bas. Oynarken güzel bir şey olunca <span class="combo"><kbd>Ctrl</kbd> <kbd>Alt</kbd> <kbd>M</kbd></span>\'ye bas.'],
      'İnmedi mi, kurulmadı mı? <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">Store sayfasını aç</a> ya da <a href="https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-windows-x64.zip" download>zip olarak indir</a> (1,8 MB). Kadraj\'ı daha önce zip\'ten kurduysan önce <a href="/windows#kurulum">buna bak</a>.'],
    check: ['/blog/sha-256-dogrulama', 'Dosyayı kendin doğrula'], close: 'Tamam',
  } : {
    mac: ['Kadraj is downloading. The first start takes three steps:', [
      'Open the zip, move Kadraj to your Applications folder and open it.',
      'macOS says “Not Opened”. Don’t click “Move to Trash”, click <b>Done</b>.',
      'In System Settings › Privacy &amp; Security, scroll to the bottom and click <b>Open Anyway</b>. Choose the same in the second warning and enter your Mac password. Before your first recording, allow Screen &amp; System Audio Recording, too, and restart Kadraj.'],
      'You see the warning because Kadraj isn’t notarized by Apple. It doesn’t mean that anything was found in the file. It comes once with every new version.'],
    win: ['Kadraj is downloading. The first start takes three steps:', [
      'Open the zip and start the <b>Kadraj.exe</b> inside.',
      'If Windows says that it protected your PC, click <b>More info</b>, then <b>Run anyway</b>.',
      'Click <b>Install</b>. You can use Kadraj without installing it, too.'],
      'You see the warning because this file isn’t signed with a paid certificate. It doesn’t mean that anything was found in it. If Windows blocks the file, install Kadraj <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">from the Microsoft Store</a>.'],
    store: ['The installer is downloading. Open it when it’s done.', [
      'Click <b>Kadraj Installer.exe</b> in your browser’s list of downloads.',
      'It installs Kadraj from the Microsoft Store. If the Store opens, click <b>Install</b>.',
      'In Kadraj, click <b>New Recording</b>, choose <b>Game</b> and <b>Only the last seconds</b>, then click <b>Keep Last Moments</b>. When something good happens in your game, press <span class="combo"><kbd>Ctrl</kbd> <kbd>Alt</kbd> <kbd>M</kbd></span>.'],
      'Nothing downloaded or installed? <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">Open the Store page</a> or <a href="https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-windows-x64.zip" download>download the zip</a> (1.8 MB). If you already have Kadraj from the zip, read <a href="/en/windows#install">this</a> first.'],
    check: ['/en/blog/verify-download-sha-256', 'Check the file yourself'], close: 'Got it',
  };
  const tell = system => {
    if (document.querySelector('.first-start[open]')) return; // two clicks, one answer
    const [title, steps, why] = firstStart[system], box = document.createElement('dialog');
    box.className = 'first-start';
    box.setAttribute('aria-labelledby', 'first-start');
    box.innerHTML = `<h2 id="first-start">${title}</h2><ol>${steps.map(s => `<li>${s}</li>`).join('')}</ol>` +
      `<p>${why}${system === 'store' ? '' : ` <a href="${firstStart.check[0]}">${firstStart.check[1]}</a>`}</p><form method="dialog"><button class="btn primary" autofocus>${firstStart.close}</button></form>`;
    box.addEventListener('click', e => { if (e.target === box) box.close(); }); // beside it
    box.addEventListener('close', () => box.remove());
    document.body.append(box);
    box.showModal();
  };
  addEventListener('click', e => {
    const a = e.target.closest?.('a[href]');
    if (!a || (phone && a.id === 'get')) return;
    const zip = a.href.includes('/releases/latest/download/Kadraj-'), installer = a.href.startsWith('https://get.microsoft.com/');
    if (!zip && !installer && !a.href.startsWith('https://apps.microsoft.com/')) return;
    const system = a.href.includes('-macos-') ? 'mac' : 'win';
    count('Download', { system, from: zip ? 'zip' : installer ? 'installer' : 'store', place: place(a) });
    if ((!zip && !installer) || e.ctrlKey || e.metaKey || e.shiftKey) return;
    a.closest('dialog')?.close();
    const box = installer && a.closest('.cta');
    if (box && !box.nextElementSibling?.matches('.got')) box.insertAdjacentHTML('afterend', turkish // stays there when the dialog is closed
      ? `<p class="got">İndi mi? <b>Kadraj Installer.exe</b>'yi aç. <a href="https://get.microsoft.com/installer/download/9PM8FCLDHMRZ">Yeniden indir</a> · <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">Store sayfası</a></p>`
      : `<p class="got">Got the file? Open <b>Kadraj Installer.exe</b>. <a href="https://get.microsoft.com/installer/download/9PM8FCLDHMRZ">Download again</a> · <a href="https://apps.microsoft.com/detail/9PM8FCLDHMRZ">Store page</a></p>`);
    setTimeout(tell, 400, installer ? 'store' : system); // the download itself comes first
  });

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

});
