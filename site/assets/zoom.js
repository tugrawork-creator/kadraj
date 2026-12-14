/* The figure about automatic zooms: the visitor types when clicks happen and sees which zooms come of it.
   The rules are those of the app, see class AutoZoom in windows/src/Rendering/ZoomTimeline.cs. */
addEventListener('DOMContentLoaded', () => {
  const figure = document.getElementById('zooms');
  if (!figure) return;
  const [clickRail, zoomRail] = figure.querySelectorAll('.rail');
  const input = figure.querySelector('input'), answer = figure.querySelector('output');
  const language = document.documentElement.lang, length = Number(figure.dataset.length);
  const show = t => t.toLocaleString(language, { maximumFractionDigits: 1 });
  const read = text => text.split(language === 'tr' ? /[\s;]+/ : /[\s;,]+/).map(t => parseFloat(t.replace(',', '.'))).filter(t => t >= 0 && t <= length);

  const zoomsOf = clicks => {
    const groups = [], zooms = [];
    for (const t of clicks.filter(t => t >= .3).sort((a, b) => a - b)) {
      const group = groups.at(-1);
      if (group && t - group[1] < 2.5 - 1e-9) group[1] = t; else groups.push([t, t]);
    }
    for (const [first, last] of groups) {
      let start = Math.max(0, first - .6), end = Math.min(length, last + 1.8);
      if (end - start < 2) { end = Math.min(length, start + 2); start = Math.max(0, Math.min(start, end - 2)); }
      const before = zooms.at(-1);
      if (before && start - before[1] < 1 - 1e-9) before[1] = Math.max(before[1], end); else zooms.push([start, end]);
    }
    return zooms;
  };

  const put = (rail, left, width, text = '') => {
    const mark = document.createElement('i');
    mark.style.left = left / length * 100 + '%';
    if (width) mark.style.width = width / length * 100 + '%';
    mark.textContent = text;
    rail.append(mark);
  };
  const draw = () => {
    const clicks = read(input.value), zooms = zoomsOf(clicks);
    clickRail.replaceChildren();
    zoomRail.replaceChildren();
    clicks.forEach(t => put(clickRail, t));
    zooms.forEach(([start, end]) => put(zoomRail, start, end - start, `${show(start)}–${show(end)}`));
    answer.textContent = zooms.length ? zooms.map(([start, end]) => figure.dataset.zoom.replace('{a}', show(start)).replace('{b}', show(end))).join(' · ') : figure.dataset.none;
  };

  /* a click on the empty rail adds one there, a click on a mark takes it away */
  clickRail.addEventListener('click', e => {
    const box = clickRail.getBoundingClientRect(), t = Math.round((e.clientX - box.left) / box.width * length * 10) / 10;
    const clicks = read(input.value), near = clicks.findIndex(c => Math.abs(c - t) / length * box.width < 12);
    if (near < 0) clicks.push(t); else clicks.splice(near, 1);
    input.value = clicks.sort((a, b) => a - b).map(show).join(' ');
    draw();
  });
  input.addEventListener('input', draw);
  figure.classList.add('live');
  draw();
});
