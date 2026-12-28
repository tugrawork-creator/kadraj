/* Makes a video small enough for a chat, inside the browser: nothing is uploaded. The file is taken apart here (MP4 and MOV),
   its pictures are decoded, made smaller and encoded again by the browser (WebCodecs), its sound is copied as it is, and both
   are put together as a new MP4. No library is used. */
(() => {
  class Refusal extends Error { constructor(why, values) { super(why); this.why = why; this.values = values || {}; } }

  /* ------------------------------------------------------------------------------------------------ Reading */

  const read = async (file, from, length) => new DataView(await file.slice(from, from + length).arrayBuffer());
  const name = (v, at) => String.fromCharCode(v.getUint8(at), v.getUint8(at + 1), v.getUint8(at + 2), v.getUint8(at + 3));
  const big = (v, at) => v.getUint32(at) * 2 ** 32 + v.getUint32(at + 4);

  /* The boxes between two places of v: [type, first byte of the content, end] */
  function boxes(v, from, end) {
    const found = [];
    while (from + 8 <= end) {
      let size = v.getUint32(from), head = 8;
      if (size === 1 && from + 16 <= end) { size = big(v, from + 8); head = 16; }
      if (size === 0) size = end - from;
      if (size < head || from + size > end) break;
      found.push([name(v, from + 4), from + head, from + size]);
      from += size;
    }
    return found;
  }

  async function findMovie(file) {
    let at = 0;
    for (let n = 0; at + 8 <= file.size && n < 10000; n++) {
      const v = await read(file, at, 16);
      if (v.byteLength < 8) break;
      let size = v.getUint32(0);
      if (size === 1 && v.byteLength === 16) size = big(v, 8);
      if (size === 0) size = file.size - at;
      if (size < 8) break;
      const type = name(v, 4);
      if (n === 0 && !['ftyp', 'moov', 'mdat', 'wide', 'free', 'skip'].includes(type)) throw new Refusal('format');
      if (type === 'moov') {
        if (size > 2 ** 28) throw new Refusal('broken');
        return read(file, at, size);
      }
      at += size;
    }
    throw new Refusal(at ? 'broken' : 'format');
  }

  function readTrack(v, from, end, clock) {
    const t = { type: '', scale: 1, width: 0, height: 0, shift: 0 }, table = {};
    const walk = (a, b) => {
      for (const [type, at, stop] of boxes(v, a, b)) {
        if (['mdia', 'minf', 'stbl', 'edts'].includes(type)) walk(at, stop);
        else if (type === 'tkhd') t.matrix = new Uint8Array(v.buffer.slice(v.byteOffset + stop - 44, v.byteOffset + stop - 8));
        else if (type === 'mdhd') t.scale = v.getUint32(at + (v.getUint8(at) ? 20 : 12)) || 1;
        else if (type === 'hdlr' && !t.type) t.type = name(v, at + 8);
        else table[type] = [at, stop];
      }
    };
    walk(from, end);
    if (t.type !== 'vide' && t.type !== 'soun') return null;
    const { stsd, stts, stsc, stsz } = table, offsets = table.stco || table.co64;
    if (!stsd || !stts || !stsc || !stsz || !offsets) return null;
    const count = v.getUint32(stsz[0] + 8), same = v.getUint32(stsz[0] + 4);
    if (!count || count > 2 ** 24 || !same && stsz[0] + 12 + count * 4 > stsz[1]) return null;
    t.count = count;
    t.size = new Uint32Array(count);
    t.offset = new Float64Array(count);
    t.time = new Float64Array(count);
    for (let i = 0; i < count; i++) t.size[i] = same || v.getUint32(stsz[0] + 12 + i * 4);

    const chunks = v.getUint32(offsets[0] + 4), wide = !table.stco, runs = v.getUint32(stsc[0] + 4);
    for (let r = 0, i = 0; r < runs; r++) {
      const at = stsc[0] + 8 + r * 12, last = r + 1 < runs ? v.getUint32(at + 12) - 1 : chunks, each = v.getUint32(at + 4);
      for (let c = v.getUint32(at) - 1; c < last && c < chunks && i < count; c++) {
        let place = wide ? big(v, offsets[0] + 8 + c * 8) : v.getUint32(offsets[0] + 8 + c * 4);
        for (let k = 0; k < each && i < count; k++, i++) { t.offset[i] = place; place += t.size[i]; }
      }
    }
    let now = 0, i = 0;
    for (let r = 0; r < v.getUint32(stts[0] + 4); r++) {
      const often = v.getUint32(stts[0] + 8 + r * 8), step = v.getUint32(stts[0] + 12 + r * 8);
      for (let k = 0; k < often && i < count; k++, now += step) t.time[i++] = now;
    }
    t.end = now;
    if (table.ctts) {
      i = 0;
      for (let r = 0; r < v.getUint32(table.ctts[0] + 4); r++) {
        const often = v.getUint32(table.ctts[0] + 8 + r * 8), later = v.getInt32(table.ctts[0] + 12 + r * 8);
        for (let k = 0; k < often && i < count; k++) t.time[i++] += later;
      }
    }
    t.key = new Uint8Array(count).fill(table.stss ? 0 : 1);
    if (table.stss) for (let r = 0; r < v.getUint32(table.stss[0] + 4); r++) t.key[v.getUint32(table.stss[0] + 8 + r * 4) - 1] = 1;
    // What the film leaves out at its beginning, and how much later than the film this track begins
    if (table.elst) {
      const long = v.getUint8(table.elst[0]) === 1, step = long ? 20 : 12;
      for (let r = 0; r < v.getUint32(table.elst[0] + 4); r++) {
        const at = table.elst[0] + 8 + r * step, lasts = long ? big(v, at) : v.getUint32(at), first = long ? v.getInt32(at + 8) * 2 ** 32 + v.getUint32(at + 12) : v.getInt32(at + 4);
        if (first < 0) { t.shift += lasts / clock; continue; }
        t.shift -= first / t.scale;
        break;
      }
    }
    t.at = n => t.time[n] / t.scale + t.shift;
    t.entry = stsd[0] + 8;
    t.format = name(v, t.entry + 4);
    t.view = v;
    return t;
  }

  const hex = (n, digits = 2) => n.toString(16).padStart(digits, '0');
  const bytes = (v, from, end) => new Uint8Array(v.buffer.slice(v.byteOffset + from, v.byteOffset + end));

  function describeVideo(t) {
    const v = t.view, end = t.entry + v.getUint32(t.entry);
    t.width = v.getUint16(t.entry + 32);
    t.height = v.getUint16(t.entry + 34);
    const more = Object.fromEntries(boxes(v, t.entry + 86, end).map(([type, at, stop]) => [type, [at, stop]]));
    const c = { codedWidth: t.width, codedHeight: t.height };
    if (more.avcC) {
      const at = more.avcC[0];
      c.codec = 'avc1.' + hex(v.getUint8(at + 1)) + hex(v.getUint8(at + 2)) + hex(v.getUint8(at + 3));
      c.description = bytes(v, ...more.avcC);
    } else if (more.hvcC) {
      const at = more.hvcC[0], first = v.getUint8(at + 1);
      let fits = v.getUint32(at + 2), turned = 0;
      for (let i = 0; i < 32; i++, fits >>>= 1) turned = (turned << 1 | fits & 1) >>> 0;
      const rest = [];
      for (let i = 0; i < 6; i++) rest.push(v.getUint8(at + 6 + i));
      while (rest.length && !rest[rest.length - 1]) rest.pop();
      c.codec = ['hvc1', ['', 'A', 'B', 'C'][first >> 6] + (first & 31), turned.toString(16), (first & 32 ? 'H' : 'L') + v.getUint8(at + 12), ...rest.map(b => b.toString(16))].join('.');
      c.description = bytes(v, ...more.hvcC);
    } else if (more.av1C) {
      const at = more.av1C[0], one = v.getUint8(at + 1), two = v.getUint8(at + 2);
      c.codec = `av01.${one >> 5}.${String(one & 31).padStart(2, '0')}${two >> 7 ? 'H' : 'M'}.${two >> 6 & 1 ? (two >> 5 & 1 ? 12 : 10) : '08'}`;
    } else if (more.vpcC) {
      const at = more.vpcC[0];
      c.codec = 'vp09.' + [v.getUint8(at + 4), v.getUint8(at + 5), v.getUint8(at + 6) >> 4].map(n => String(n).padStart(2, '0')).join('.');
    } else throw new Refusal('codec', { codec: t.format });
    return c;
  }

  /* The description of AAC, wherever a MOV has hidden it */
  function describeSound(t) {
    const v = t.view, end = t.entry + v.getUint32(t.entry);
    if (t.format !== 'mp4a') return null;
    for (let at = t.entry + 36; at + 8 <= end; at++) {
      const size = v.getUint32(at);
      if (name(v, at + 4) !== 'esds' || size < 12 || at + size > end) continue;
      const entry = new Uint8Array(36 + size), old = bytes(v, t.entry, t.entry + 36);
      entry.set(old);
      entry.fill(0, 16, 24);                                     // as in an MP4, without what a MOV adds
      new DataView(entry.buffer).setUint32(0, entry.length);
      entry.set(bytes(v, at, at + size), 36);
      return entry;
    }
    return null;
  }

  async function open(file) {
    const v = await findMovie(file), inside = boxes(v, 8 + (v.getUint32(0) === 1 ? 8 : 0), v.byteLength);
    const head = inside.find(b => b[0] === 'mvhd');
    if (!head) throw new Refusal('broken');
    if (inside.some(b => b[0] === 'mvex')) throw new Refusal('pieces');
    const clock = v.getUint32(head[1] + (v.getUint8(head[1]) ? 20 : 12)) || 1;
    const tracks = inside.filter(b => b[0] === 'trak').map(b => readTrack(v, b[1], b[2], clock)).filter(Boolean);
    const video = tracks.find(t => t.type === 'vide'), sounds = tracks.filter(t => t.type === 'soun');
    if (!video) throw new Refusal('broken');
    const film = { file, video, config: describeVideo(video), sound: sounds[0] || null, others: Math.max(0, sounds.length - 1) };
    // The last picture stays as long as the others do on average.
    let last = 0;
    for (let i = 0; i < video.count; i++) last = Math.max(last, video.at(i));
    film.length = last + video.end / video.scale / video.count;
    film.fps = video.count / Math.max(0.001, video.end / video.scale);
    if (film.sound) film.soundEntry = describeSound(film.sound);
    return film;
  }

  /* ------------------------------------------------------------------------------------------------ Choosing */

  /* The most pictures for so many bits. Below about 0.05 bits per point a game turns into blocks. */
  function choose(film, rate) {
    const long = Math.max(film.video.width, film.video.height), all = [];
    const even = n => Math.max(2, Math.round(n / 2) * 2), fast = Math.min(60, Math.round(film.fps) || 30);
    for (const side of new Set([Math.min(long, 1920), 1600, 1280, 960, 854, 640, 480].filter(s => s <= long)))
      for (const fps of new Set([fast, Math.min(fast, 30)])) {
        const width = even(film.video.width * side / long), height = even(film.video.height * side / long);
        all.push({ width, height, fps, points: width * height * fps, worth: width * height * fps ** 0.8 });
      }
    all.sort((a, b) => b.worth - a.worth);
    return all.find(o => rate / o.points >= 0.05) || all[all.length - 1];
  }

  /* Which packets of the sound belong to the piece */
  function cutSound(film, from, until) {
    const s = film.sound;
    if (!s || !film.soundEntry) return null;
    let a = 0;
    while (a + 1 < s.count && s.at(a + 1) <= from) a++;
    if (a) a--;                                                  // AAC needs the one before
    let b = a, size = 0;
    while (b < s.count && s.at(b) < until) size += s.size[b++];
    return b > a ? { a, b, size, skip: Math.max(0, from - s.at(a)), wait: Math.max(0, s.at(a) - from) } : null;
  }

  /* ------------------------------------------------------------------------------------------------ Pictures */

  /* Goes on when the browser has done something; asks by itself now and then, in case it does not say so. */
  const rest = (...coders) => new Promise(done => {
    const timer = setTimeout(done, 100);
    for (const c of coders) c.addEventListener('dequeue', () => { clearTimeout(timer); done(); }, { once: true });
  });

  async function* packets(film, a, b) {
    const t = film.video;
    let block = null, from = 0;
    for (let i = a; i < b; i++) {
      if (!block || t.offset[i] < from || t.offset[i] + t.size[i] > from + block.byteLength) {
        from = t.offset[i];
        block = await film.file.slice(from, from + Math.max(t.size[i], 2 ** 23)).arrayBuffer();
        if (block.byteLength < t.size[i]) throw new Refusal('broken');
      }
      yield [i, new Uint8Array(block, t.offset[i] - from, t.size[i])];
    }
  }

  async function encode(film, from, until, look, rate, tell, stop) {
    const t = film.video, out = { chunks: [], size: 0, config: null };
    let problem = null, first = null, due = -Infinity, n = 0;
    const canvas = document.createElement('canvas');
    canvas.width = look.width;
    canvas.height = look.height;
    const pen = canvas.getContext('2d', { alpha: false });
    pen.imageSmoothingQuality = 'high';
    const config = { codec: 'avc1.64002a', width: look.width, height: look.height, bitrate: Math.round(rate), framerate: look.fps, avc: { format: 'avc' } };
    if (!(await VideoEncoder.isConfigSupported(config)).supported) config.codec = 'avc1.42002a';
    if (!(await VideoEncoder.isConfigSupported(config)).supported) throw new Refusal('encoder');
    const fail = e => { problem = problem || e; };
    const encoder = new VideoEncoder({
      error: fail,
      output: (chunk, about) => {
        const data = new Uint8Array(chunk.byteLength);
        chunk.copyTo(data);
        if (about && about.decoderConfig && about.decoderConfig.description) {
          const d = about.decoderConfig.description;
          out.config = ArrayBuffer.isView(d) ? new Uint8Array(d.buffer, d.byteOffset, d.byteLength).slice() : new Uint8Array(d.slice(0));
        }
        out.chunks.push({ data, time: chunk.timestamp, key: chunk.type === 'key' });
        out.size += data.length;
      }
    });
    encoder.configure(config);
    const decoder = new VideoDecoder({
      error: fail,
      output: frame => {
        try {
          const at = frame.timestamp / 1e6;
          if (problem || at < from - 0.0005 || at >= until - 0.0005 || at < due - 0.25 / look.fps) return;
          due = Math.max(at, due + 1 / look.fps);
          if (first === null) { first = at; due = at + 1 / look.fps; }
          pen.drawImage(frame, 0, 0, look.width, look.height);
          const small = new VideoFrame(canvas, { timestamp: Math.round((at - first) * 1e6) });
          encoder.encode(small, { keyFrame: n++ % Math.max(1, look.fps * 4) === 0 });
          small.close();
          tell((at - from) / (until - from));
        } catch (e) { fail(e); } finally { frame.close(); }
      }
    });
    try {
      if (!(await VideoDecoder.isConfigSupported(film.config)).supported) throw new Refusal('codec', { codec: t.format });
      decoder.configure(film.config);
      // From the last whole picture before the piece to the first one after everything in it is there
      let a = 0, b = t.count;
      for (let i = 0; i < t.count; i++) if (t.key[i] && t.at(i) <= from) a = i;
      for (let i = t.count - 1; i > a && t.key[i] | t.at(i) >= until; i--) if (t.key[i] && t.at(i) >= until) b = i;
      for await (const [i, data] of packets(film, a, b)) {
        while (!problem && !stop.now && (decoder.decodeQueueSize > 8 || encoder.encodeQueueSize > 8)) await rest(decoder, encoder);
        if (problem) throw problem;
        if (stop.now) throw new Refusal('stopped');
        decoder.decode(new EncodedVideoChunk({ type: t.key[i] || i === a ? 'key' : 'delta', timestamp: Math.round(t.at(i) * 1e6), data }));
      }
      await decoder.flush();
      await encoder.flush();
      if (problem) throw problem;
    } finally {
      if (decoder.state !== 'closed') decoder.close();
      if (encoder.state !== 'closed') encoder.close();
    }
    if (!out.chunks.length || !out.config) throw new Refusal('broken');
    out.late = Math.max(0, first - from);
    return out;
  }

  /* ------------------------------------------------------------------------------------------------ Writing */

  const u16 = n => [n >> 8 & 255, n & 255], u32 = n => [n / 2 ** 24 & 255, n >> 16 & 255, n >> 8 & 255, n & 255];
  function box(type, ...parts) {
    const all = parts.map(p => p instanceof Uint8Array ? p : Uint8Array.from(p)), size = all.reduce((sum, p) => sum + p.length, 8);
    const b = new Uint8Array(size);
    b.set(u32(size));
    for (let i = 0; i < 4; i++) b[4 + i] = type.charCodeAt(i);
    let at = 8;
    for (const p of all) { b.set(p, at); at += p.length; }
    return b;
  }
  const list = numbers => {
    const b = new Uint8Array(numbers.length * 4), v = new DataView(b.buffer);
    numbers.forEach((n, i) => v.setUint32(i * 4, n));
    return b;
  };
  /* The same number again and again is written once. */
  const runs = numbers => {
    const all = [];
    for (const n of numbers) if (all.length && all[all.length - 1][1] === n) all[all.length - 1][0]++; else all.push([1, n]);
    return [u32(all.length), list(all.flat())];
  };
  const text = s => Uint8Array.from(s, c => c.charCodeAt(0));
  const MOVIE = 1000, PICTURES = 90000;

  function track(id, t, places) {
    const isVideo = t.kind === 'vide', full = [0, 0, 0, 0], length = Math.round((t.lasts + t.wait) * MOVIE);
    const edits = [];
    if (t.wait > 0.0005) edits.push([Math.round(t.wait * MOVIE), 0xffffffff]);
    edits.push([Math.round(t.lasts * MOVIE), Math.round(t.skip * t.scale)]);
    const table = [
      box('stsd', full, u32(1), t.entry),
      box('stts', full, ...runs(t.steps)),
      ...(t.later && t.later.some(n => n) ? [box('ctts', full, ...runs(t.later))] : []),
      ...(isVideo ? [box('stss', full, u32(t.keys.length), list(t.keys))] : []),
      box('stsc', full, u32(places.length), list(places.flatMap((p, i) => [i + 1, p.count, 1]))),
      box('stsz', full, u32(0), u32(t.data.length), list(t.data.map(d => d.length))),
      box('stco', full, u32(places.length), list(places.map(p => p.at)))
    ];
    return box('trak',
      box('tkhd', [0, 0, 0, 3], u32(0), u32(0), u32(id), u32(0), u32(length), u32(0), u32(0), u16(0), u16(0), isVideo ? u16(0) : u16(256), u16(0), t.matrix, u16(t.width), u16(0), u16(t.height), u16(0)),
      box('edts', box('elst', full, u32(edits.length), ...edits.map(([lasts, at]) => [...u32(lasts), ...u32(at), 0, 1, 0, 0]))),
      box('mdia',
        box('mdhd', full, u32(0), u32(0), u32(t.scale), u32(t.steps.reduce((a, b) => a + b, 0)), u16(0x55c4), u16(0)),
        box('hdlr', full, u32(0), text(t.kind), u32(0), u32(0), u32(0), text(isVideo ? 'Video\0' : 'Sound\0')),
        box('minf',
          isVideo ? box('vmhd', [0, 0, 0, 1], u32(0), u32(0)) : box('smhd', full, u32(0)),
          box('dinf', box('dref', full, u32(1), box('url ', [0, 0, 0, 1]))),
          box('stbl', ...table))));
  }

  const PLAIN = Uint8Array.from([...u32(65536), ...u32(0), ...u32(0), ...u32(0), ...u32(65536), ...u32(0), ...u32(0), ...u32(0), ...u32(0x40000000)]);

  /* A picture that a telephone has turned keeps its turn: the parts that move it are as large as the new picture. */
  function turned(matrix, width, height) {
    const m = matrix.slice(), v = new DataView(m.buffer), a = v.getInt32(0), b = v.getInt32(4), c = v.getInt32(12), d = v.getInt32(16);
    v.setInt32(24, (a < 0 ? -a : 0) * width + (c < 0 ? -c : 0) * height);
    v.setInt32(28, (b < 0 ? -b : 0) * width + (d < 0 ? -d : 0) * height);
    return m;
  }

  async function write(film, pictures, look, sound, lasts) {
    const chunks = pictures.chunks, times = chunks.map(c => Math.round(c.time * PICTURES / 1e6)), order = times.slice().sort((a, b) => a - b);
    const shift = Math.max(0, ...order.map((t, i) => t - times[i])), end = Math.max(order[order.length - 1] + 1, Math.round((lasts - pictures.late) * PICTURES));
    const all = [{
      kind: 'vide', scale: PICTURES, width: look.width, height: look.height, matrix: turned(film.video.matrix, look.width, look.height), lasts: lasts - pictures.late, wait: pictures.late, skip: shift / PICTURES,
      data: chunks.map(c => c.data), steps: order.map((t, i) => (i + 1 < order.length ? order[i + 1] : end) - t), later: times.map((t, i) => t - order[i] + shift),
      keys: chunks.flatMap((c, i) => c.key ? [i + 1] : []),
      entry: box('avc1', u32(0), u16(0), u16(1), u32(0), u32(0), u32(0), u32(0), u16(look.width), u16(look.height), u32(0x480000), u32(0x480000), u32(0), u16(1), new Uint8Array(32), u16(24), u16(65535),
        box('avcC', pictures.config), box('colr', text('nclx'), u16(1), u16(1), u16(1), [0]))
    }];
    if (sound) {
      const s = film.sound, data = [], steps = [];
      for (let i = sound.a; i < sound.b; i++) {
        data.push(new Uint8Array(await film.file.slice(s.offset[i], s.offset[i] + s.size[i]).arrayBuffer()));
        steps.push((i + 1 < s.count ? s.time[i + 1] : s.end) - s.time[i]);
      }
      all.push({ kind: 'soun', scale: s.scale, width: 0, height: 0, matrix: PLAIN, lasts: lasts - sound.wait, wait: sound.wait, skip: sound.skip, data, steps, entry: film.soundEntry });
    }
    // A second of pictures, then a second of sound, so that it plays while it loads
    const places = all.map(() => []), order2 = [], next = all.map(() => 0), clock = all.map(() => 0);
    for (let second = 1; next.some((n, i) => n < all[i].data.length); second++)
      all.forEach((t, i) => {
        const from = next[i];
        while (next[i] < t.data.length && clock[i] < second * t.scale) clock[i] += t.steps[next[i]++];
        if (next[i] === from) return;
        const part = t.data.slice(from, next[i]);
        places[i].push({ count: part.length, at: 0 });
        order2.push([places[i][places[i].length - 1], part]);
      });
    const start = box('ftyp', text('isom'), u32(512), text('isomiso2avc1mp41'));
    const movie = () => box('moov',
      box('mvhd', u32(0), u32(0), u32(0), u32(MOVIE), u32(Math.round(lasts * MOVIE)), u32(65536), u16(256), u16(0), u32(0), u32(0), PLAIN, new Uint8Array(24), u32(all.length + 1)),
      ...all.map((t, i) => track(i + 1, t, places[i])));
    let at = start.length + movie().length + 8;
    const first = at;
    for (const [place, part] of order2) { place.at = at; for (const d of part) at += d.length; }
    const head = new Uint8Array(8);
    head.set(u32(at - first + 8));
    head.set(text('mdat'), 4);
    return new Blob([start, movie(), head, ...order2.flatMap(o => o[1])], { type: 'video/mp4' });
  }

  /* ------------------------------------------------------------------------------------------------ All together */

  const shrink = {
    open, Refusal,
    /* limit: bytes that the new file may have. tell(part, attempt); stop.now = true ends it. */
    async make(film, limit, from, until, tell = () => {}, stop = {}) {
      until = Math.min(until, film.length);
      const lasts = until - from;
      if (!(lasts > 0.05)) throw new Refusal('piece');
      const sound = cutSound(film, from, until), extra = 4000 + lasts * film.fps * 16 + (sound ? (sound.b - sound.a) * 8 : 0);
      const LEAST = 120000, left = (limit * 0.97 - extra - (sound ? sound.size : 0)) * 8;
      if (left / lasts < LEAST) throw new Refusal('long', { seconds: Math.max(0, limit * 0.97 * 8 / (LEAST + (extra + (sound ? sound.size : 0)) * 8 / lasts)) });
      let rate = Math.min(left / lasts, 20e6);
      const look = choose(film, rate);
      rate = Math.min(rate, look.points * 0.2);                  // more than that nobody sees
      for (let attempt = 1; attempt <= 4; attempt++) {
        const pictures = await encode(film, from, until, look, rate, part => tell(Math.min(1, Math.max(0, part)), attempt), stop);
        const blob = await write(film, pictures, look, sound, lasts);
        if (blob.size <= limit) return { blob, look, lasts, attempt, sound: !!sound };
        rate *= Math.min(0.95, limit * 0.95 / blob.size);
      }
      throw new Refusal('encoder');
    }
  };
  window.kadrajShrink = shrink;

  addEventListener('DOMContentLoaded', () => {
    const form = document.getElementById('shrink');
    if (!form) return;
    const say = JSON.parse(form.dataset.say), { file, limit, from, until, go, end } = form.elements, status = form.querySelector('output'), bar = form.querySelector('progress'), result = form.querySelector('.result');
    const show = (n, digits = 0) => n.toLocaleString(document.documentElement.lang, { maximumFractionDigits: digits });
    const fill = (what, values = {}) => (say[what] || say.other).replace(/\{(\w+)\}/g, (all, key) => key in values ? values[key] : all);
    const clock = seconds => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;
    /* 1:05, 65 or 65,5 */
    const parse = (value, other) => {
      const parts = value.trim().replace(',', '.').split(':').map(Number);
      return !value.trim() ? other : parts.some(n => !(n >= 0)) ? NaN : parts.reduce((sum, n) => sum * 60 + n, 0);
    };
    let film = null, stop = {}, address = null;
    form.hidden = false;
    const works = 'VideoEncoder' in window && 'VideoDecoder' in window;
    if (!works) { status.textContent = say.browser; file.disabled = true; }

    const clear = () => { result.hidden = true; result.replaceChildren(); if (address) URL.revokeObjectURL(address); address = null; };
    const explain = e => { status.textContent = fill(e instanceof Refusal ? e.why : 'other', e instanceof Refusal ? { ...e.values, seconds: e.values.seconds ? clock(e.values.seconds) : '' } : {}); if (!(e instanceof Refusal)) console.error(e); };
    async function take(chosen) {
      if (!chosen || !works) return;
      clear();
      film = null;
      go.disabled = true;
      try {
        film = await open(chosen);
        until.value = clock(film.length);
        until.placeholder = clock(film.length);
        from.value = '0:00';
        go.disabled = false;
        status.textContent = fill('chosen', { name: chosen.name, size: show(chosen.size / 1e6, 1), length: clock(film.length), width: film.video.width, height: film.video.height, fps: show(film.fps) })
          + (film.sound && !film.soundEntry ? ' ' + say.silent : film.others ? ' ' + say.first : '');
      } catch (e) { explain(e); }
    }
    file.addEventListener('change', () => take(file.files[0]));
    for (const type of ['dragover', 'drop']) form.addEventListener(type, e => { e.preventDefault(); if (type === 'drop' && !go.hidden) take(e.dataTransfer.files[0]); });
    end.addEventListener('click', () => { stop.now = true; });
    form.addEventListener('submit', async e => {
      e.preventDefault();
      if (!film || go.hidden) return;
      const a = parse(from.value, 0), typed = parse(until.value, film.length), b = until.value === clock(film.length) ? film.length : typed;
      if (!(a >= 0 && b > a && a < film.length)) { status.textContent = say.piece; return; }
      const most = limit.value * 1e6;
      if (film.file.size <= most && a === 0 && b >= film.length) { status.textContent = fill('fits', { limit: limit.value }); return; }
      clear();
      stop = {};
      go.hidden = true;
      end.hidden = bar.hidden = false;
      file.disabled = limit.disabled = true;
      bar.value = 0;
      status.textContent = fill('working', { percent: '0' });
      try {
        const made = await shrink.make(film, most, a, b, (part, attempt) => { bar.value = part; status.textContent = fill(attempt > 1 ? 'again' : 'working', { percent: show(part * 100) }); }, stop);
        address = URL.createObjectURL(made.blob);
        const video = document.createElement('video'), link = document.createElement('a');
        video.src = address;
        video.controls = video.playsInline = true;
        link.href = address;
        link.download = film.file.name.replace(/\.[^.]*$/, '') + `-${limit.value}mb.mp4`;
        link.className = 'btn';
        link.textContent = say.save;
        result.append(video, link);
        result.hidden = false;
        status.textContent = fill('done', { size: show(made.blob.size / 1e6, 1), width: made.look.width, height: made.look.height, fps: made.look.fps });
      } catch (x) { explain(x); } finally {
        go.hidden = false;
        end.hidden = bar.hidden = true;
        file.disabled = limit.disabled = false;
      }
    });
  });
})();
