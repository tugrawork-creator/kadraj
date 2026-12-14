/* kadraj.space: all pages, Turkish and English */
document.documentElement.classList.add('js'); // without this file nothing waits to be revealed
/* The visitor's system decides which download comes first. On phones both are offered. */
const os = /Windows NT/.test(navigator.userAgent) ? 'win' : /Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints < 2 ? 'mac' : ''; // an iPad calls itself a Mac
if (os) document.documentElement.dataset.os = os;

addEventListener('DOMContentLoaded', () => {
  const $ = id => document.getElementById(id);
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ---- the video: plays while on screen, stays still if the visitor paused it ---- */
  const stage = $('stage'), pp = $('pp');
  if (stage) {
    const take = stage.querySelector(os === 'win' ? 'video.s-win' : 'video.s-mac'); // the other one is never loaded
    let held = reduce || navigator.connection?.saveData === true;
    const play = () => take.play().catch(() => {});
    const sync = () => {
      stage.classList.toggle('paused', take.paused);
      pp.setAttribute('aria-label', take.paused ? pp.dataset.play : pp.dataset.pause);
    };
    take.addEventListener('playing', () => stage.classList.add('on'), { once: true }); // until then the still is shown
    take.addEventListener('play', sync);
    take.addEventListener('pause', sync);
    pp.hidden = false;
    pp.addEventListener('click', () => { held = !take.paused; held ? take.pause() : play(); });
    sync();
    /* the page itself comes first, then the video */
    const watch = () => new IntersectionObserver(es => { if (!es.at(-1).isIntersecting) take.pause(); else if (!held) play(); }, { threshold: .1 }).observe(stage);
    document.readyState === 'complete' ? watch() : addEventListener('load', watch);
  }

  /* ---- the button in the menu ---- */
  const download = os && document.querySelector('.get.' + os);
  if (download) { $('get').href = download.href; $('get').download = ''; }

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

  /* ---- glass highlight follows the pointer ---- */
  document.querySelectorAll('.lg').forEach(el => el.addEventListener('pointermove', e => {
    const r = el.getBoundingClientRect();
    el.style.setProperty('--mx', ((e.clientX - r.left) / r.width * 100) + '%');
    el.style.setProperty('--my', ((e.clientY - r.top) / r.height * 100) + '%');
  }));

  /* ---- reveal on scroll ---- */
  const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: .12 });
  document.querySelectorAll('.reveal').forEach((el, i) => { el.style.transitionDelay = (i % 3) * 70 + 'ms'; io.observe(el); });
});
