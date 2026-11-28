(() => {
  const params = new URLSearchParams(location.search);
  const isPreview = params.get('preview') === '1';
  const isObs = params.get('obs') === '1';

  const hudRig = document.getElementById('hudRig');
  const hudWidget = document.getElementById('hudWidget');
  const hudLayout = document.getElementById('hudLayout');
  const clockPanel = document.getElementById('clockPanel');
  const clockTime = document.getElementById('clockTime');
  const clockDate = document.getElementById('clockDate');
  const hudMain = document.getElementById('hudMain');
  const hudBody = document.getElementById('hudBody');
  const requesterWrap = document.getElementById('requesterWrap');
  const reqLabel = document.getElementById('reqLabel');
  const reqName = document.getElementById('reqName');
  const lyricsBar = document.getElementById('lyricsBar');
  const lyricPrev = document.getElementById('lyricPrev');
  const lyricCurrent = document.getElementById('lyricCurrent');
  const lyricNext = document.getElementById('lyricNext');
  const waveCanvas = document.getElementById('waveCanvas');
  const ctx = waveCanvas.getContext('2d');
  const scanSweep = document.getElementById('scanSweep');
  const microProgress = document.getElementById('microProgress');
  const hudTime = document.getElementById('hudTime');
  const hudClock = document.getElementById('hudClock');
  const marqueeTrack = document.getElementById('marqueeTrack');
  const marqueeA = document.getElementById('marqueeA');
  const marqueeB = document.getElementById('marqueeB');
  const radialRing = document.getElementById('radialRing');
  const ringFg = document.getElementById('ringFg');
  const coverBox = document.getElementById('coverBox');
  const coverImgA = document.getElementById('coverImgA');
  const coverImgB = document.getElementById('coverImgB');
  const coverFallback = document.getElementById('coverFallback');

  const THEMES = {
    'ow2-cyan':      { accent: '#36cbff', deep: '#1493ff', bright: '#b3f5ff', rgb: [54, 203, 255] },
    'mercy-gold':    { accent: '#ffcf48', deep: '#ff9518', bright: '#fff0b3', rgb: [255, 207, 72] },
    'sombra-violet': { accent: '#c06bff', deep: '#7a2eff', bright: '#eccaff', rgb: [192, 107, 255] },
    'signal-amber':  { accent: '#ff9018', deep: '#e05300', bright: '#ffe1a6', rgb: [255, 144, 24] },
    'talon-red':     { accent: '#ff4252', deep: '#c81428', bright: '#ffb8c0', rgb: [255, 66, 82] }
  };

  let adaptivePalette = THEMES['ow2-cyan'];
  let activePalette = THEMES['ow2-cyan'];

  let state = {
    bars: new Array(48).fill(0),
    energy: 0,
    audioActive: false,
    media: {
      title: '',
      artist: '',
      sourceApp: '',
      isPlaying: false,
      positionSec: 0,
      durationSec: 0,
      hasCover: false,
      coverUrl: '',
      hasLyrics: false,
      lyricsVersion: ''
    },
    config: {
      scale: 0.74,
      rotateY: 0,
      rotateZ: 0,
      skewX: 0,
      opacity: 1.0,
      theme: 'adaptive',
      waveStyle: 'harmonics',
      barCount: 44,
      glowIntensity: 1.0,
      sharpness: 1.15,
      timeDisplay: 'none',
      clockPosition: 'above',
      clockShowDate: true,
      showCover: true,
      coverPosition: 'left',
      showLyrics: false,
      lyricsPosition: 'right',
      lyricsMode: 'karaoke_flat',
      lyricsHighlightColor: 'white',
      lyricsShowPrev: true,
      lyricsShowNext: false,
      lyricsOffsetSec: 0.4,
      showRequester: false,
      requesterLabel: 'SONG REQUESTED BY:',
      requesterName: 'EXAMPLETTVUSER67',
      autoHideWhenPaused: false,
      toastMode: false,
      toastDurationSec: 7,
      showAlignmentGhost: true,
      clickThrough: true
    }
  };

  // Visual animation state
  let displayBars = new Float32Array(64);
  let peakDots = new Float32Array(64);
  let terrainHistory = [];
  let terrainFrameSkip = 0;
  let prismAngle = 0;
  let lastLabel = '';
  let lastCoverUrl = '';
  let coverSlotA = true;
  let toastTimer = null;
  let toastVisible = true;
  let phase = 0;

  // Synced lyrics state & smooth timeline interpolation
  let lyricsLines = [];
  let lastLyricsVersion = '';
  let lastLyricIdx = -99;
  let lastLyricMode = '';
  let lastLyricText = '';
  let curCharEls = [];
  let curShownCount = 0;
  let curCursorEl = null;
  let curNowWord = null;
  let curNowCount = -1;
  let tlBasePos = 0;
  let tlBaseTime = performance.now();
  let tlPlaying = false;
  let lastRawPos = -1;
  const previewStartMs = performance.now();

  async function fetchLyrics(version) {
    try {
      const res = await fetch(`/api/lyrics?v=${encodeURIComponent(version)}`, { cache: 'no-store' });
      if (!res.ok) return;
      const payload = await res.json();
      if (version !== lastLyricsVersion) return;
      lyricsLines = Array.isArray(payload.lines) ? payload.lines : [];
      lastLyricIdx = -99;
      lastLyricText = '';
    } catch { }
  }

  function getCurrentPosSec() {
    let pos = tlBasePos;
    if (tlPlaying) {
      pos += (performance.now() - tlBaseTime) / 1000;
    }
    const dur = state.media && state.media.durationSec > 0 ? state.media.durationSec : 0;
    if (dur > 0) pos = Math.min(pos, dur);
    return Math.max(0, pos);
  }

  function buildLyricChars(el, txt) {
    el.innerHTML = '';
    curCharEls = [];
    curShownCount = 0;
    curCursorEl = null;
    curNowWord = null;
    curNowCount = -1;
    txt.split(/(\s+)/).forEach((part) => {
      if (!part) return;
      if (/^\s+$/.test(part)) {
        el.appendChild(document.createTextNode(' '));
        return;
      }
      const ws = document.createElement('span');
      ws.className = 'w' + (part.length > 18 ? ' long' : '');
      Array.from(part).forEach((ch) => {
        const s = document.createElement('span');
        s.className = 'c';
        s.textContent = ch;
        ws.appendChild(s);
        curCharEls.push(s);
      });
      el.appendChild(ws);
    });
  }

  function setLyricReveal(count) {
    const n = curCharEls.length;
    if (!n) return;
    const c = Math.max(0, Math.min(count, n));
    if (c === curShownCount) return;
    if (c > curShownCount) {
      for (let k = curShownCount; k < c; k++) curCharEls[k].classList.add('on');
    } else {
      for (let k = c; k < curShownCount; k++) curCharEls[k].classList.remove('on');
    }
    curShownCount = c;
  }

  function setLyricNowWord(count) {
    const activeWord = (count > 0 && curCharEls[count - 1]) ? curCharEls[count - 1].parentNode : null;
    if (curNowWord === activeWord && curNowCount === count) return;
    if (curNowWord && curNowWord !== activeWord) {
      const prev = curNowWord.children;
      for (let k = 0; k < prev.length; k++) prev[k].classList.remove('now');
    }
    if (activeWord) {
      const cur = activeWord.children;
      for (let k = 0; k < cur.length; k++) {
        cur[k].classList.toggle('now', cur[k].classList.contains('on'));
      }
    }
    curNowWord = activeWord;
    curNowCount = count;
  }

  function setLyricCursor(on) {
    const target = (on && curShownCount > 0) ? curCharEls[curShownCount - 1] : null;
    if (curCursorEl === target) return;
    if (curCursorEl) curCursorEl.classList.remove('last');
    curCursorEl = target;
    if (target) target.classList.add('last');
  }

  function applyLyricModeClasses(mode) {
    lyricsBar.classList.remove('lm-classic', 'lm-typing', 'lm-letters', 'lm-karaoke', 'lm-jump', 'lm-flat');
    if (mode === 'typing') lyricsBar.classList.add('lm-typing');
    else if (mode === 'letters') lyricsBar.classList.add('lm-letters');
    else if (mode === 'karaoke') lyricsBar.classList.add('lm-karaoke');
    else if (mode === 'jump') lyricsBar.classList.add('lm-jump');
    else if (mode === 'karaoke_flat') lyricsBar.classList.add('lm-flat');
    else lyricsBar.classList.add('lm-classic');
  }

  function updateLyricsDisplay() {
    const cfg = state.config || {};
    const m = state.media || {};
    const enabled = cfg.showLyrics !== false;
    const pos = cfg.lyricsPosition || 'above';
    const mode = cfg.lyricsMode || 'karaoke';
    const hlColor = cfg.lyricsHighlightColor === 'white' ? 'white' : 'accent';

    const isSide = pos === 'left' || pos === 'right';
    hudMain.classList.toggle('lyrics-side', isSide);
    lyricsBar.classList.toggle('pos-below', pos === 'below');
    lyricsBar.classList.toggle('pos-left', pos === 'left');
    lyricsBar.classList.toggle('pos-right', pos === 'right');
    lyricsBar.classList.toggle('hl-white', hlColor === 'white');
    lyricsBar.classList.toggle('hl-accent', hlColor !== 'white');

    if (mode !== lastLyricMode) {
      lastLyricMode = mode;
      applyLyricModeClasses(mode);
      lastLyricIdx = -99;
      lastLyricText = '';
    }

    if (!enabled) {
      lyricsBar.classList.remove('visible');
      return;
    }

    const showPrev = cfg.lyricsShowPrev !== false;
    const showNext = cfg.lyricsShowNext !== false;
    let prevText = '';
    let curText = '';
    let nextText = '';
    let lineStart = 0;
    let lineNext = 4.5;
    let t = 0;
    let idx = -1;

    if (!lyricsLines.length) {
      // Live Preview demo lyrics so the user can see prev/current/next, all 6 modes & both highlight colors
      if (isPreview && !m.hasLyrics) {
        const cycle = ((performance.now() - previewStartMs) / 1000) % 9.0;
        const firstHalf = cycle < 4.5;
        idx = firstHalf ? -701 : -702;
        prevText = firstHalf ? 'I follow the Moskva down to Gorky Park' : 'Take me to the magic of the moment';
        curText = firstHalf ? 'Take me to the magic of the moment' : 'On a glory night, where the children dream away';
        nextText = firstHalf ? 'On a glory night, where the children dream away' : 'In the wind of change...';
        lineStart = firstHalf ? 0 : 4.5;
        lineNext = firstHalf ? 4.5 : 9.0;
        t = cycle;
      } else {
        lyricsBar.classList.remove('visible');
        return;
      }
    } else {
      const offset = typeof cfg.lyricsOffsetSec === 'number' ? cfg.lyricsOffsetSec : 0.4;
      t = getCurrentPosSec() + offset;

      for (let i = 0; i < lyricsLines.length; i++) {
        if (lyricsLines[i].t <= t) idx = i;
        else break;
      }

      // Find previous non-empty line
      for (let k = idx - 1; k >= 0; k--) {
        const candidate = (lyricsLines[k].text || '').trim();
        if (candidate) {
          prevText = candidate;
          break;
        }
      }

      curText = idx >= 0 ? (lyricsLines[idx].text || '').trim() : '';

      // Find next non-empty line
      for (let j = idx + 1; j < lyricsLines.length; j++) {
        const candidate = (lyricsLines[j].text || '').trim();
        if (candidate) {
          nextText = candidate;
          break;
        }
      }

      if (!curText) {
        curText = '♪';
      }

      lineStart = idx >= 0 ? lyricsLines[idx].t : 0;
      lineNext = (idx >= 0 && lyricsLines[idx + 1]) ? lyricsLines[idx + 1].t : lineStart + 5;
    }

    lyricsBar.classList.add('visible');

    if (idx !== lastLyricIdx || curText !== lastLyricText) {
      lastLyricIdx = idx;
      lastLyricText = curText;
      if (mode === 'classic') {
        curCharEls = [];
        lyricCurrent.textContent = curText;
        lyricCurrent.classList.remove('lyric-enter');
        void lyricCurrent.offsetWidth;
        lyricCurrent.classList.add('lyric-enter');
      } else {
        lyricCurrent.classList.remove('lyric-enter');
        buildLyricChars(lyricCurrent, curText);
      }
    }

    // Keep prev & next lines always in sync independently of current-line animation mode
    if (lyricPrev.textContent !== prevText) lyricPrev.textContent = prevText;
    if (lyricNext.textContent !== nextText) lyricNext.textContent = nextText;
    lyricPrev.classList.toggle('hidden', !showPrev || !prevText);
    lyricNext.classList.toggle('hidden', !showNext || !nextText);

    // Per-character / per-word animation update (from SpotifyLyricsWallpaper)
    if (mode !== 'classic' && curCharEls.length > 0) {
      const n = curCharEls.length;
      const dur = Math.max(0.35, lineNext - lineStart) * 0.82;
      const isKaraokeLike = mode === 'karaoke' || mode === 'jump' || mode === 'karaoke_flat';
      const win = isKaraokeLike ? dur : Math.min(dur, n * 0.14);
      const p = win > 0 ? (t - lineStart) / win : 1;
      const cnt = p >= 1 ? n : Math.floor(Math.max(0, p) * n) + 1;

      setLyricReveal(cnt);
      setLyricCursor(mode === 'typing' && p < 1);
      if (mode === 'jump' || mode === 'karaoke_flat') {
        setLyricNowWord(p >= 1 ? 0 : cnt);
      } else {
        setLyricNowWord(0);
      }
    }
  }

  // Enable native WinForms dragging anywhere on the overlay when unlocked
  document.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    if (!isPreview && !isObs && window.chrome && window.chrome.webview) {
      e.preventDefault();
      window.chrome.webview.postMessage('drag-start');
    }
  });

  function resizeCanvas() {
    const rect = waveCanvas.getBoundingClientRect();
    const cfg = state.config || {};
    const sharp = Math.max(1, Math.min(2, cfg.sharpness ?? 1.25));
    const dpr = Math.min((window.devicePixelRatio || 1) * sharp, 3.5);
    const w = Math.max(1, Math.round(rect.width * dpr));
    const h = Math.max(1, Math.round(rect.height * dpr));
    if (waveCanvas.width !== w || waveCanvas.height !== h) {
      waveCanvas.width = w;
      waveCanvas.height = h;
    }
  }
  resizeCanvas();
  window.addEventListener('resize', resizeCanvas);

  function applyTheme(themeName) {
    const pal = themeName === 'adaptive'
      ? adaptivePalette
      : (THEMES[themeName] || THEMES['ow2-cyan']);
    activePalette = pal;

    const root = document.documentElement.style;
    root.setProperty('--hud-accent', pal.accent);
    root.setProperty('--hud-accent-deep', pal.deep);
    root.setProperty('--hud-accent-bright', pal.bright);
    root.setProperty('--hud-accent-rgb', pal.rgb.join(', '));
  }

  function extractCoverColor(img) {
    try {
      const c = document.createElement('canvas');
      c.width = 24;
      c.height = 24;
      const g = c.getContext('2d');
      g.drawImage(img, 0, 0, 24, 24);
      const data = g.getImageData(0, 0, 24, 24).data;

      const BINS = 18;
      const bins = Array.from({ length: BINS }, () => ({ w: 0, r: 0, g: 0, b: 0 }));

      for (let i = 0; i < data.length; i += 4) {
        const r = data[i], gr = data[i + 1], b = data[i + 2];
        const max = Math.max(r, gr, b);
        const min = Math.min(r, gr, b);
        const delta = max - min;
        if (max < 36 || delta < 18) continue;
        const sat = delta / max;
        if (sat < 0.18) continue;

        let hue = 0;
        if (max === r) hue = ((gr - b) / delta) % 6;
        else if (max === gr) hue = (b - r) / delta + 2;
        else hue = (r - gr) / delta + 4;
        hue = ((hue * 60) + 360) % 360;

        const val = max / 255;
        const weight = sat * sat * (0.35 + 0.65 * val);
        const idx = Math.floor(hue / (360 / BINS)) % BINS;
        bins[idx].w += weight;
        bins[idx].r += r * weight;
        bins[idx].g += gr * weight;
        bins[idx].b += b * weight;
      }

      let bestR = 54, bestG = 203, bestB = 255, bestW = 0;
      for (const bin of bins) {
        if (bin.w > bestW) {
          bestW = bin.w;
          bestR = Math.round(bin.r / bin.w);
          bestG = Math.round(bin.g / bin.w);
          bestB = Math.round(bin.b / bin.w);
        }
      }
      // Boost brightness so it always reads crisply over gameplay
      const boost = (v) => Math.min(255, Math.round(v * 0.78 + 56));
      const deep = (v) => Math.max(20, Math.round(v * 0.62));
      const bright = (v) => Math.min(255, Math.round(v * 0.55 + 115));

      const r = boost(bestR), g2 = boost(bestG), b = boost(bestB);
      adaptivePalette = {
        accent: `rgb(${r}, ${g2}, ${b})`,
        deep: `rgb(${deep(r)}, ${deep(g2)}, ${deep(b)})`,
        bright: `rgb(${bright(r)}, ${bright(g2)}, ${bright(b)})`,
        rgb: [r, g2, b]
      };
      if (state.config.theme === 'adaptive') applyTheme('adaptive');
    } catch { }
  }

  function setCover(url, hasCover) {
    if (!hasCover || !url) {
      if (lastCoverUrl !== '') {
        lastCoverUrl = '';
        coverImgA.classList.remove('active');
        coverImgB.classList.remove('active');
        coverFallback.classList.remove('hidden');
      }
      return;
    }

    if (url === lastCoverUrl) return;
    lastCoverUrl = url;

    const incoming = coverSlotA ? coverImgA : coverImgB;
    const outgoing = coverSlotA ? coverImgB : coverImgA;
    coverSlotA = !coverSlotA;

    incoming.onload = () => {
      incoming.classList.add('active');
      outgoing.classList.remove('active');
      coverFallback.classList.add('hidden');
      extractCoverColor(incoming);
    };
    incoming.onerror = () => {
      incoming.classList.remove('active');
      if (!outgoing.classList.contains('active')) {
        coverFallback.classList.remove('hidden');
      }
    };
    incoming.src = url;
  }

  let scanProgress = 1.2; // 0..1 sweeps across canvas on track change

  function triggerScanSweep() {
    scanProgress = 0;
  }

  function applyIncomingState(data) {
    state = data;
    const cfg = data.config || state.config;
    const m = data.media || state.media;

    // Move mode visual cue
    if (!isPreview && !isObs) {
      document.body.classList.toggle('unlocked', cfg.clickThrough === false);
    }

    // Crisp native zoom scaling (avoids GPU bitmap blur from CSS transform: scale)
    const isSideLyrics = cfg.showLyrics !== false && (cfg.lyricsPosition === 'left' || cfg.lyricsPosition === 'right');
    const isSideClock = cfg.clockPosition === 'left' || cfg.clockPosition === 'right';
    const previewMaxScale = (isSideLyrics && isSideClock) ? 0.78 : ((isSideLyrics || isSideClock) ? 0.90 : 1.05);
    const scale = isPreview ? Math.min(cfg.scale ?? 1, previewMaxScale) : (cfg.scale ?? 1);
    const rotY = cfg.rotateY ?? 15;
    const rotZ = cfg.rotateZ ?? -3;
    const skewX = cfg.skewX ?? -11;
    hudRig.style.zoom = String(scale);
    const isFlat = Math.abs(rotY) < 0.05 && Math.abs(rotZ) < 0.05 && Math.abs(skewX) < 0.05;
    if (isFlat) {
      hudRig.style.transform = 'none';
      hudRig.style.transformStyle = 'flat';
    } else {
      hudRig.style.transform = `rotateY(${rotY}deg) rotateZ(${rotZ}deg) skewX(${skewX}deg)`;
      hudRig.style.transformStyle = 'preserve-3d';
    }
    hudRig.style.opacity = cfg.opacity ?? 0.96;

    // Subtle crispness contrast on canvas & cover art (leaving text 100% native vector sharp)
    const sharp = Math.max(1, Math.min(2, cfg.sharpness ?? 1.25));
    const mediaFilter = sharp > 1.02 ? `contrast(${(1 + (sharp - 1) * 0.16).toFixed(2)})` : 'none';
    waveCanvas.style.filter = mediaFilter;
    coverBox.style.filter = mediaFilter;

    // Theme
    applyTheme(cfg.theme || 'ow2-cyan');

    // Cover visibility, position (left/right) & image
    const showCover = cfg.showCover !== false;
    coverBox.classList.toggle('hidden', !showCover);
    hudWidget.classList.toggle('no-cover', !showCover);
    hudBody.classList.toggle('cover-left', cfg.coverPosition === 'left');
    setCover(m.coverUrl, m.hasCover);

    // Sync timeline anchor for 60 FPS lyrics interpolation
    const rawPos = typeof m.positionSec === 'number' ? m.positionSec : 0;
    const playingNow = !!m.isPlaying;
    if (data.trackChanged || Math.abs(rawPos - lastRawPos) > 0.01 || playingNow !== tlPlaying) {
      tlBasePos = rawPos;
      tlBaseTime = performance.now();
      lastRawPos = rawPos;
      tlPlaying = playingNow;
    }

    // Fetch updated lyrics whenever track or lyricsVersion changes
    const lVer = m.lyricsVersion || '';
    if (data.trackChanged) {
      lyricsLines = [];
      lastLyricIdx = -99;
      lastLyricsVersion = '';
    }
    if (m.hasLyrics && lVer && lVer !== lastLyricsVersion) {
      lastLyricsVersion = lVer;
      fetchLyrics(lVer);
    } else if (!m.hasLyrics && lastLyricsVersion !== '') {
      lastLyricsVersion = '';
      lyricsLines = [];
      lastLyricIdx = -99;
    }

    // Requester badge
    const showReq = cfg.showRequester === true && (cfg.requesterName || '').trim().length > 0;
    requesterWrap.classList.toggle('visible', showReq);
    if (showReq) {
      reqLabel.textContent = (cfg.requesterLabel || 'SONG REQUESTED BY:').toUpperCase();
      reqName.textContent = (cfg.requesterName || '').toUpperCase();
    }

    // Track title & marquee
    const hasTrack = (m.title || '').trim().length > 0;
    const label = hasTrack
      ? (m.artist ? `${m.title} - ${m.artist}` : m.title).toUpperCase()
      : 'WIND OF CHANGE - SCORPIONS';

    if (label !== lastLabel) {
      lastLabel = label;
      const html = `${escapeHtml(label)}<span class="marquee-divider">•</span>`;
      marqueeA.innerHTML = html;
      marqueeB.innerHTML = html;
      // Adapt scroll speed to text length so short & long titles scroll at uniform pace
      const sec = Math.max(9, Math.min(26, label.length * 0.34));
      marqueeTrack.style.animationDuration = `${sec.toFixed(1)}s`;
    }

    // Play / Pause state
    const activePlay = m.isPlaying || data.audioActive;
    marqueeTrack.classList.toggle('paused', !activePlay && hasTrack);
    radialRing.classList.toggle('playing', activePlay);

    // Progress (micro bar + radial ring)
    const pct = m.durationSec > 0 ? Math.max(0, Math.min(1, m.positionSec / m.durationSec)) : 0;
    microProgress.style.width = `${(pct * 100).toFixed(1)}%`;
    const circumference = 37.7;
    ringFg.style.strokeDashoffset = (circumference * (1 - (m.durationSec > 0 ? pct : 0.28))).toFixed(2);

    // Track change sweep & toast visibility
    if (data.trackChanged) {
      triggerScanSweep();
      if (cfg.toastMode && !isPreview) {
        toastVisible = true;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => { toastVisible = false; }, (cfg.toastDurationSec || 7) * 1000);
      }
    }

    // Auto-hide logic
    const shouldHide =
      !isPreview &&
      cfg.clickThrough !== false &&
      ((cfg.autoHideWhenPaused && !activePlay) || (cfg.toastMode && !toastVisible));
    hudRig.classList.toggle('hud-hidden', shouldHide);
  }

  function escapeHtml(s) {
    return s.replace(/[&<>"']/g, (ch) => ({
      '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
    }[ch]));
  }

  function formatSec(sec) {
    const s = Math.max(0, Math.floor(sec || 0));
    const m = Math.floor(s / 60);
    const r = s % 60;
    return `${m}:${r < 10 ? '0' : ''}${r}`;
  }

  function formatClockNow() {
    const d = new Date();
    const hh = d.getHours();
    const mm = d.getMinutes();
    return `${hh < 10 ? '0' : ''}${hh}:${mm < 10 ? '0' : ''}${mm}`;
  }

  const RU_DAYS = ['ВС', 'ПН', 'ВТ', 'СР', 'ЧТ', 'ПТ', 'СБ'];
  const RU_MONTHS = ['ЯНВ', 'ФЕВ', 'МАР', 'АПР', 'МАЙ', 'ИЮН', 'ИЮЛ', 'АВГ', 'СЕН', 'ОКТ', 'НОЯ', 'ДЕК'];

  function formatDateNow() {
    const d = new Date();
    return `${RU_DAYS[d.getDay()]}, ${d.getDate()} ${RU_MONTHS[d.getMonth()]}`;
  }

  function updateTimeDisplay() {
    const cfg = state.config || {};
    const m = state.media || {};
    const mode = cfg.timeDisplay || 'track';
    const clockPos = cfg.clockPosition || 'none';
    const showDate = cfg.clockShowDate !== false;

    const clockStr = formatClockNow();
    const dateStr = formatDateNow();

    // 1. Standalone Clock Panel (above / below / left / right / none)
    const isSideClock = clockPos === 'left' || clockPos === 'right';
    hudLayout.classList.toggle('clock-side', isSideClock);
    clockPanel.classList.toggle('pos-below', clockPos === 'below');
    clockPanel.classList.toggle('pos-left', clockPos === 'left');
    clockPanel.classList.toggle('pos-right', clockPos === 'right');

    if (clockPos === 'none') {
      clockPanel.classList.remove('visible');
    } else {
      if (clockTime.textContent !== clockStr) clockTime.textContent = clockStr;
      if (clockDate.textContent !== dateStr) clockDate.textContent = dateStr;
      clockDate.classList.toggle('hidden', !showDate);
      clockPanel.classList.add('visible');
    }

    // 2. Track Time inside ticker strip
    hudClock.classList.remove('visible');
    if (mode === 'none') {
      hudTime.classList.remove('visible');
      return;
    }

    const dur = m.durationSec || 0;
    const pos = getCurrentPosSec();
    const trackStr = dur > 0 ? `${formatSec(pos)} / ${formatSec(dur)}` : (isPreview ? '1:42 / 3:58' : '');

    if (trackStr) {
      if (hudTime.textContent !== trackStr) hudTime.textContent = trackStr;
      hudTime.classList.add('visible');
    } else {
      hudTime.classList.remove('visible');
    }
  }

  // 60 FPS High-DPI Canvas Waveform Renderer
  function renderFrame() {
    updateLyricsDisplay();
    updateTimeDisplay();
    resizeCanvas();
    const w = waveCanvas.width;
    const h = waveCanvas.height;
    const mid = h * 0.5;
    const cfg = state.config || {};
    const style = cfg.waveStyle || 'ow2-bars';
    const count = Math.max(20, Math.min(56, cfg.barCount || 38));
    const glow = Math.max(0, Math.min(2, cfg.glowIntensity ?? 1.0));
    const raw = Array.isArray(state.bars) ? state.bars : [];
    const energy = state.energy || 0;
    const active = state.audioActive || (state.media && state.media.isPlaying);

    phase += active ? 0.08 : 0.03;

    ctx.clearRect(0, 0, w, h);

    // Map 48 backend bands -> `count` display bars with Overwatch-accurate silhouette
    for (let i = 0; i < count; i++) {
      let srcIdx;
      if (style === 'mirror-bars') {
        // Bass in center, treble symmetrically outward
        const distFromCenter = Math.abs((i + 0.5) / count - 0.5) * 2; // 0..1
        srcIdx = Math.floor(distFromCenter * (raw.length - 1));
      } else {
        // Balanced full-width OW2 waveform distribution
        srcIdx = Math.floor((i / Math.max(1, count - 1)) * (raw.length - 1));
      }

      let target = (raw[srcIdx] || 0) / 100;

      // Gentle idle shimmer in preview or when paused so the HUD feels alive
      if (!state.audioActive) {
        if (isPreview) {
          target = 0.18 + 0.34 * Math.abs(Math.sin(phase * 0.75 + i * 0.36)) * (0.55 + 0.45 * Math.cos(phase * 0.35 - i * 0.14));
        } else {
          target = 0.04 + 0.025 * Math.sin(phase + i * 0.25);
        }
      } else {
        // Subtle natural envelope taper at extreme edges (like OW2 video)
        const edge = Math.sin(((i + 0.5) / count) * Math.PI);
        target = Math.min(1, target * (0.78 + 0.28 * Math.pow(edge, 0.35)));
      }

      const prev = displayBars[i];
      displayBars[i] = target > prev
        ? prev + (target - prev) * 0.55
        : prev + (target - prev) * 0.24;

      if (displayBars[i] > peakDots[i]) peakDots[i] = displayBars[i];
      else peakDots[i] = Math.max(displayBars[i], peakDots[i] - 0.014);
    }

    const [r, g, b] = activePalette.rgb;
    const padX = w * 0.024;
    const usableW = w - padX * 2;
    const maxHalfH = h * 0.43;

    if (style === 'terrain') {
      // SIGNAL 1: 3D Wireframe Mountain Terrain
      const cols = Math.min(44, Math.max(24, count));
      terrainFrameSkip = (terrainFrameSkip + 1) % 2;
      if (terrainFrameSkip === 0) {
        const row = new Float32Array(cols);
        for (let i = 0; i < cols; i++) {
          const n = i / (cols - 1);
          const env = Math.sin(n * Math.PI);
          const bIdx = Math.min(count - 1, Math.floor(n * count));
          row[i] = Math.min(1.15, displayBars[bIdx] * (0.45 + 0.78 * env));
        }
        terrainHistory.unshift(row);
        if (terrainHistory.length > 14) terrainHistory.pop();
      }

      const cx = w * 0.5;
      const baseY = h * 0.90;
      const spreadX = w * 0.47;
      const depthY = h * 0.54;
      const maxRows = 14;

      ctx.save();
      ctx.lineJoin = 'round';
      for (let rowIdx = terrainHistory.length - 1; rowIdx >= 0; rowIdx--) {
        const data = terrainHistory[rowIdx];
        const depth = rowIdx / maxRows;
        const persp = 1 - depth * 0.46;
        const yOff = baseY - depth * depthY;
        const alpha = Math.max(0.16, 1 - depth * 0.78);

        ctx.beginPath();
        let maxVal = 0;
        for (let c = 0; c < data.length; c++) {
          const nx = (c / (data.length - 1)) * 2 - 1;
          const x = cx + nx * spreadX * persp;
          const amp = data[c] * (h * 0.56) * persp;
          if (data[c] > maxVal) maxVal = data[c];
          const y = yOff - amp;
          if (c === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        }
        ctx.lineTo(cx + spreadX * persp, yOff + 6);
        ctx.lineTo(cx - spreadX * persp, yOff + 6);
        ctx.closePath();
        ctx.fillStyle = 'rgba(10, 17, 28, 0.78)';
        ctx.fill();

        ctx.beginPath();
        for (let c = 0; c < data.length; c++) {
          const nx = (c / (data.length - 1)) * 2 - 1;
          const x = cx + nx * spreadX * persp;
          const amp = data[c] * (h * 0.56) * persp;
          const y = yOff - amp;
          if (c === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        }
        const hot = maxVal > 0.65 && rowIdx < 3;
        ctx.strokeStyle = hot
          ? `rgba(255, 255, 255, ${alpha.toFixed(2)})`
          : (rowIdx === 0 ? activePalette.bright : `rgba(${r}, ${g}, ${b}, ${alpha.toFixed(2)})`);
        ctx.lineWidth = rowIdx === 0 ? 1.8 : 1.05;
        ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.85 * glow).toFixed(2)})`;
        ctx.shadowBlur = (rowIdx < 3 ? 10 : 3) * glow;
        ctx.stroke();
      }
      ctx.restore();
    } else if (style === 'ribbon') {
      // SIGNAL 2: Fairlight 3D Waveform Ribbon
      ctx.save();
      const slices = 12;
      const pts = 64;
      const cx = w * 0.5;
      const cy = h * 0.52;
      const spanX = w * 0.86;

      for (let s = 0; s < slices; s++) {
        const t = s / (slices - 1);
        const zShift = (t - 0.5) * 1.5;
        const offsetX = zShift * (w * 0.05);
        const offsetY = zShift * (h * 0.14);
        const alpha = 0.24 + 0.76 * (1 - Math.abs(t - 0.5) * 1.55);

        ctx.beginPath();
        for (let i = 0; i < pts; i++) {
          const u = i / (pts - 1);
          const env = Math.sin(u * Math.PI);
          const bIdx = Math.min(count - 1, Math.floor(u * count));
          const val = displayBars[bIdx] || 0;
          const wave =
            Math.sin(u * Math.PI * 3 + phase * 1.25 + s * 0.28) * (h * 0.10 + val * h * 0.34) +
            Math.cos(u * Math.PI * 7 - phase * 0.85 + s * 0.16) * (h * 0.04 + val * h * 0.14);
          const x = cx - spanX * 0.5 + u * spanX + offsetX;
          const y = cy + offsetY + wave * env;
          if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        }

        const isCenter = s === Math.floor(slices / 2);
        ctx.strokeStyle = isCenter
          ? `rgba(255, 255, 255, ${Math.min(1, alpha + 0.15).toFixed(2)})`
          : `rgba(${r}, ${g}, ${b}, ${(alpha * 0.85).toFixed(2)})`;
        ctx.lineWidth = isCenter ? 1.8 : 1.0;
        ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.85 * glow).toFixed(2)})`;
        ctx.shadowBlur = (isCenter ? 10 : 5) * glow;
        ctx.stroke();
      }
      ctx.restore();
    } else if (style === 'oscilloscope') {
      // SIGNAL 3: Dual-Beam CRT Oscilloscope
      ctx.save();
      // Precision graticule
      ctx.strokeStyle = `rgba(${r}, ${g}, ${b}, 0.22)`;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(padX, mid); ctx.lineTo(w - padX, mid);
      ctx.moveTo(w * 0.5, 4); ctx.lineTo(w * 0.5, h - 4);
      ctx.stroke();
      const step = Math.max(18, usableW / 12);
      for (let gx = padX; gx <= w - padX; gx += step) {
        ctx.beginPath(); ctx.moveTo(gx, mid - 3); ctx.lineTo(gx, mid + 3); ctx.stroke();
      }

      const len = 128;
      const synthWave = (u) => {
        const b1 = displayBars[Math.min(count - 1, Math.floor(u * count * 0.35))] || 0;
        const b2 = displayBars[Math.min(count - 1, Math.floor(u * count * 0.75))] || 0;
        const b3 = displayBars[Math.min(count - 1, Math.floor(u * count))] || 0;
        const env = 0.25 + 0.75 * Math.sin(u * Math.PI);
        return env * (
          Math.sin(u * Math.PI * 4 + phase * 1.4) * (0.14 + b1 * 0.62) +
          Math.sin(u * Math.PI * 10 - phase * 2.1) * (b2 * 0.32) +
          Math.cos(u * Math.PI * 18 + phase * 3.0) * (b3 * 0.18)
        );
      };

      // Carrier glow beam
      ctx.beginPath();
      for (let i = 0; i < len; i++) {
        const u = i / (len - 1);
        const x = padX + u * usableW;
        const base = synthWave(u);
        const carrier = Math.sin(i * 1.9 + phase * 4.5) * (0.10 + energy * 0.26);
        const y = mid + Math.max(-1, Math.min(1, base + carrier)) * maxHalfH;
        if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
      }
      ctx.strokeStyle = `rgba(${r}, ${g}, ${b}, 0.75)`;
      ctx.lineWidth = 1.5;
      ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.9 * glow).toFixed(2)})`;
      ctx.shadowBlur = 12 * glow;
      ctx.stroke();

      // Hot phosphor primary beam
      ctx.beginPath();
      for (let i = 0; i < len; i++) {
        const u = i / (len - 1);
        const x = padX + u * usableW;
        const y = mid + Math.max(-1, Math.min(1, synthWave(u))) * maxHalfH;
        if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
      }
      ctx.strokeStyle = '#ffffff';
      ctx.lineWidth = 1.9;
      ctx.shadowColor = activePalette.bright;
      ctx.shadowBlur = 8 * glow;
      ctx.stroke();
      ctx.restore();
    } else if (style === 'harmonics') {
      // SIGNAL 4: Fairlight Harmonic Profiles + Envelope Contour
      ctx.save();
      const padTop = h * 0.12;
      const padBot = h * 0.10;
      const usableH = h - padTop - padBot;
      const slotW = usableW / count;
      const barW = Math.max(2, slotW * 0.68);
      const pts = [];

      ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.8 * glow).toFixed(2)})`;
      ctx.shadowBlur = 8 * glow;

      for (let i = 0; i < count; i++) {
        const val = displayBars[i];
        const x = padX + i * slotW + (slotW - barW) * 0.5;
        const bh = Math.max(2, val * usableH);
        const y = h - padBot - bh;
        pts.push({ x: x + barW * 0.5, y });

        const grad = ctx.createLinearGradient(0, h - padBot, 0, y);
        grad.addColorStop(0, activePalette.deep);
        grad.addColorStop(0.65, activePalette.accent);
        grad.addColorStop(1, activePalette.bright);
        ctx.fillStyle = grad;
        ctx.fillRect(x, y, barW, bh);

        // Peak hold cap
        const py = h - padBot - peakDots[i] * usableH;
        ctx.fillStyle = '#ffffff';
        ctx.fillRect(x, py - 2, barW, 1.8);
      }

      // Fairlight dark+bright envelope contour line over the harmonic bars
      if (pts.length > 1) {
        ctx.shadowBlur = 0;
        ctx.beginPath();
        pts.forEach((p, idx) => idx === 0 ? ctx.moveTo(p.x, p.y) : ctx.lineTo(p.x, p.y));
        ctx.strokeStyle = 'rgba(6, 10, 18, 0.85)';
        ctx.lineWidth = 3.2;
        ctx.stroke();
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = 1.4;
        ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.85 * glow).toFixed(2)})`;
        ctx.shadowBlur = 6 * glow;
        ctx.stroke();
      }
      ctx.restore();
    } else if (style === 'prism') {
      // SIGNAL 5: 3D Isometric Frequency Prism (center prism + symmetric frequency wings)
      ctx.save();
      prismAngle += 0.012 + energy * 0.035;
      const cx = w * 0.5;
      const cy = h * 0.5;
      const layers = 14;
      const baseSize = h * 0.42;

      // Subtle symmetric frequency wings flanking the prism so the wide HUD deck feels balanced
      const wingSlots = 14;
      const wingSpan = w * 0.28;
      for (let i = 0; i < wingSlots; i++) {
        const u = i / (wingSlots - 1);
        const val = displayBars[Math.min(count - 1, Math.floor(u * count * 0.7))] || 0;
        const barH = Math.max(2, val * h * 0.56);
        const dx = w * 0.17 + u * wingSpan;
        const alpha = (1 - u * 0.7) * 0.65;
        ctx.fillStyle = `rgba(${r}, ${g}, ${b}, ${alpha.toFixed(2)})`;
        ctx.fillRect(cx - dx, cy - barH * 0.5, 2.2, barH);
        ctx.fillRect(cx + dx, cy - barH * 0.5, 2.2, barH);
      }

      for (let l = 0; l < layers; l++) {
        const t = l / (layers - 1);
        const bIdx = Math.min(count - 1, Math.floor(t * count));
        const amp = displayBars[bIdx] || 0;
        const rad = baseSize * (0.62 + amp * 0.72);
        const yOff = (t - 0.5) * (h * 0.56);
        const rot = prismAngle + t * 0.42;

        ctx.beginPath();
        for (let k = 0; k <= 4; k++) {
          const a = rot + (k * Math.PI) / 2;
          const px = cx + Math.cos(a) * rad * 1.95;
          const py = cy + yOff + Math.sin(a) * rad * 0.42;
          if (k === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
        }
        ctx.strokeStyle = amp > 0.58
          ? `rgba(255, 255, 255, ${(0.45 + t * 0.5).toFixed(2)})`
          : `rgba(${r}, ${g}, ${b}, ${(0.28 + t * 0.65).toFixed(2)})`;
        ctx.lineWidth = amp > 0.58 ? 1.6 : 1.05;
        ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.9 * glow).toFixed(2)})`;
        ctx.shadowBlur = 8 * glow;
        ctx.stroke();
      }
      ctx.restore();
    } else if (style === 'matrix') {
      // SIGNAL 6: Channel Activity Matrix (5 compact segmented VU rows)
      ctx.save();
      const channels = [
        { name: 'SUB ', a: 0.00, b: 0.14 },
        { name: 'BASS', a: 0.14, b: 0.30 },
        { name: 'MID ', a: 0.30, b: 0.55 },
        { name: 'HIGH', a: 0.55, b: 0.78 },
        { name: 'AIR ', a: 0.78, b: 1.00 }
      ];
      const padTop = h * 0.09;
      const rowH = (h - padTop * 2) / channels.length;
      const labelW = w * 0.13;
      const meterX = padX + labelW;
      const meterW = usableW - labelW;
      const segs = 24;
      const segGap = Math.max(1.5, meterW * 0.009);
      const segW = (meterW - segGap * (segs - 1)) / segs;

      const fontSize = Math.max(8, Math.round(rowH * 0.74));
      ctx.font = `700 ${fontSize}px Consolas, monospace`;
      ctx.textBaseline = 'middle';

      channels.forEach((ch, idx) => {
        const i0 = Math.floor(ch.a * count);
        const i1 = Math.max(i0 + 1, Math.floor(ch.b * count));
        let sum = 0;
        for (let i = i0; i < i1; i++) sum += displayBars[i] || 0;
        const val = Math.min(1, sum / (i1 - i0));

        const y = padTop + idx * rowH;
        ctx.shadowBlur = 0;
        ctx.fillStyle = activePalette.bright;
        ctx.fillText(ch.name, padX, y + rowH * 0.52);

        const lit = Math.round(val * segs);
        const barH = Math.max(2.5, rowH * 0.62);
        const barY = y + (rowH - barH) * 0.5;

        for (let s = 0; s < segs; s++) {
          const sx = meterX + s * (segW + segGap);
          if (s < lit) {
            ctx.fillStyle = s > segs * 0.78 ? '#ffffff' : activePalette.accent;
            ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.85 * glow).toFixed(2)})`;
            ctx.shadowBlur = 6 * glow;
            ctx.fillRect(sx, barY, segW, barH);
          } else {
            ctx.shadowBlur = 0;
            ctx.fillStyle = `rgba(${r}, ${g}, ${b}, 0.13)`;
            ctx.fillRect(sx, barY, segW, barH);
          }
        }
      });
      ctx.restore();
    } else if (style === 'pulse-wave') {
      // Luminous center horizon core line
      ctx.save();
      const coreAlpha = 0.28 + Math.min(0.55, energy * 0.6);
      ctx.fillStyle = `rgba(${r}, ${g}, ${b}, ${coreAlpha.toFixed(2)})`;
      ctx.fillRect(0, mid - 0.75, w, 1.5);
      ctx.restore();

      // Smooth dual-mirrored electric wave (inspired by video 2 upgraded to OW2 glow)
      ctx.save();
      ctx.beginPath();
      for (let i = 0; i < count; i++) {
        const x = padX + (i / (count - 1)) * usableW;
        const y = mid - Math.max(2, displayBars[i] * maxHalfH);
        if (i === 0) ctx.moveTo(x, y);
        else {
          const px = padX + ((i - 1) / (count - 1)) * usableW;
          const py = mid - Math.max(2, displayBars[i - 1] * maxHalfH);
          ctx.quadraticCurveTo(px, py, (px + x) * 0.5, (py + y) * 0.5);
        }
      }
      for (let i = count - 1; i >= 0; i--) {
        const x = padX + (i / (count - 1)) * usableW;
        const y = mid + Math.max(2, displayBars[i] * maxHalfH);
        ctx.lineTo(x, y);
      }
      ctx.closePath();

      const grad = ctx.createLinearGradient(0, mid - maxHalfH, 0, mid + maxHalfH);
      grad.addColorStop(0, `rgba(${r}, ${g}, ${b}, 0.92)`);
      grad.addColorStop(0.5, 'rgba(255, 255, 255, 0.95)');
      grad.addColorStop(1, `rgba(${r}, ${g}, ${b}, 0.92)`);

      ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.85 * glow).toFixed(2)})`;
      ctx.shadowBlur = 14 * glow;
      ctx.fillStyle = grad;
      ctx.fill();
      ctx.restore();
    } else {
      // Luminous center horizon core line
      ctx.save();
      const coreAlpha = 0.28 + Math.min(0.55, energy * 0.6);
      ctx.fillStyle = `rgba(${r}, ${g}, ${b}, ${coreAlpha.toFixed(2)})`;
      ctx.fillRect(0, mid - 0.75, w, 1.5);
      ctx.restore();

      // Authentic Overwatch 2 DAY 26 Symmetric Shield-Blue Bars
      const slotW = usableW / count;
      const barW = Math.max(2, slotW * 0.56);

      ctx.save();
      ctx.shadowColor = `rgba(${r}, ${g}, ${b}, ${(0.82 * glow).toFixed(2)})`;
      ctx.shadowBlur = 11 * glow;

      for (let i = 0; i < count; i++) {
        const val = displayBars[i];
        const halfH = Math.max(2.2, val * maxHalfH);
        const x = padX + i * slotW + (slotW - barW) * 0.5;
        const yTop = mid - halfH;
        const totalH = halfH * 2;

        // Vertical gradient: bright cyan tips -> rich shield blue -> white-hot luminous core
        const grad = ctx.createLinearGradient(0, yTop, 0, yTop + totalH);
        grad.addColorStop(0.0, activePalette.bright);
        grad.addColorStop(0.24, activePalette.accent);
        grad.addColorStop(0.5, val > 0.32 ? '#ffffff' : activePalette.bright);
        grad.addColorStop(0.76, activePalette.accent);
        grad.addColorStop(1.0, activePalette.bright);

        ctx.fillStyle = grad;
        roundRect(ctx, x, yTop, barW, totalH, Math.min(barW * 0.45, 2.5));
        ctx.fill();

        // Subtle crisp peak spark on strong transients
        if (peakDots[i] > 0.42 && peakDots[i] - val > 0.05) {
          const pHalf = peakDots[i] * maxHalfH;
          ctx.fillStyle = 'rgba(255, 255, 255, 0.72)';
          ctx.fillRect(x, mid - pHalf - 2, barW, 1.6);
          ctx.fillRect(x, mid + pHalf + 0.5, barW, 1.6);
        }
      }
      ctx.restore();
    }

    // Canvas-native track-change scanline sweep (avoids Chromium transparent-WebView2 DOM layer glitch)
    if (scanProgress < 1.15) {
      scanProgress += 0.045;
      const sx = scanProgress * w;
      const sw = w * 0.14;
      const sg = ctx.createLinearGradient(sx - sw, 0, sx + sw, 0);
      sg.addColorStop(0, 'rgba(255,255,255,0)');
      sg.addColorStop(0.5, `rgba(${r}, ${g}, ${b}, 0.55)`);
      sg.addColorStop(0.65, 'rgba(255,255,255,0.65)');
      sg.addColorStop(1, 'rgba(255,255,255,0)');
      ctx.fillStyle = sg;
      ctx.fillRect(0, 0, w, h);
    }

    requestAnimationFrame(renderFrame);
  }

  function roundRect(c, x, y, w, h, rad) {
    c.beginPath();
    c.moveTo(x + rad, y);
    c.lineTo(x + w - rad, y);
    c.quadraticCurveTo(x + w, y, x + w, y + rad);
    c.lineTo(x + w, y + h - rad);
    c.quadraticCurveTo(x + w, y + h, x + w - rad, y + h);
    c.lineTo(x + rad, y + h);
    c.quadraticCurveTo(x, y + h, x, y + h - rad);
    c.lineTo(x, y + rad);
    c.quadraticCurveTo(x, y, x + rad, y);
    c.closePath();
  }

  // Connect to 60 FPS WebSocket telemetry
  function connectWs() {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    const ws = new WebSocket(`${proto}//${location.host}/ws`);
    ws.onmessage = (e) => {
      try { applyIncomingState(JSON.parse(e.data)); } catch { }
    };
    ws.onclose = () => setTimeout(connectWs, 1000);
    ws.onerror = () => { try { ws.close(); } catch { } };
  }

  connectWs();
  requestAnimationFrame(renderFrame);
})();
