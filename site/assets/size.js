/* The calculator for the size of a recording. The two rates of Kadraj are those of the app, see
   windows/src/Capture/ScreenRecorder.cs and Sources/Kadraj/Recording/ScreenRecorder.swift. The usual ones (Mbps at 30 and
   60 fps) are what YouTube recommends for uploads, as in the table on the page: https://support.google.com/youtube/answer/1722171 */
const usual = { '1280x720': [5, 7.5], '1920x1080': [8, 12], '2560x1440': [16, 24], '3840x2160': [45, 68] };
addEventListener('DOMContentLoaded', () => {
  const form = document.getElementById('size');
  if (!form) return;
  const { hours, minutes, picture, fps, way, rate } = form.elements, [answer, detail] = form.querySelectorAll('output > *');
  const show = (n, digits, least = 0) => n.toLocaleString(document.documentElement.lang, { maximumFractionDigits: digits, minimumFractionDigits: least });
  const read = field => Math.max(0, parseFloat(field.value.replace(',', '.')) || 0); // 12,5 and 12.5, whatever language the browser speaks
  const size = bytes => bytes >= 1e9 ? `${show(bytes / 1e9, bytes < 1e11 ? 2 : 1)} GB` : `${show(bytes / 1e6, 0)} MB`;

  /* counts 1024 bytes as 1 KB and cuts off after three digits */
  const explorer = bytes => {
    const [n, unit] = bytes >= 1000 * 2 ** 20 ? [bytes / 2 ** 30, 'GB'] : [bytes / 2 ** 20, 'MB'], digits = !n || n >= 100 ? 0 : n >= 10 ? 1 : 2;
    return `${show(Math.floor(n * 10 ** digits) / 10 ** digits, digits, digits)} ${unit}`;
  };

  const draw = () => {
    const own = way.value === 'own', typical = way.value === 'usual';
    for (const option of picture.options) option.disabled = typical && !usual[option.value];
    if (typical && !usual[picture.value]) picture.value = '1920x1080';
    const [width, height] = picture.value.split('x').map(Number), points = width * height * fps.value / 1e6;
    picture.parentNode.hidden = fps.parentNode.hidden = own;
    rate.parentNode.hidden = !own;
    const speed = own ? read(rate) : typical ? usual[picture.value][fps.value === '60' ? 1 : 0] : way.value === 'mac' ? Math.min(40, Math.max(2, points * .08)) : Math.min(80, points * .12);
    const bytes = speed * 1e6 / 8 * (read(hours) * 3600 + read(minutes) * 60);
    answer.textContent = size(bytes);
    detail.textContent = form.dataset.detail.replace('{rate}', show(speed, 1)).replace('{minute}', show(speed * 7.5, 1)).replace('{explorer}', explorer(bytes));
  };
  form.addEventListener('input', draw);
  addEventListener('pageshow', draw); // on the way back the browser fills in the old values after this script has run
  form.addEventListener('submit', e => e.preventDefault());
  form.hidden = false;
  draw();
});
