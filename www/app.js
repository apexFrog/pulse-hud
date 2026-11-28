(() => {
  let config = null;
  let saveTimer = null;

  const els = {
    audioDot: document.getElementById('audioDot'),
    npTrack: document.getElementById('npTrack'),
    npSource: document.getElementById('npSource'),
    btnPrev: document.getElementById('btnPrev'),
    btnPlayPause: document.getElementById('btnPlayPause'),
    btnNext: document.getElementById('btnNext'),
    btnToggleOverlay: document.getElementById('btnToggleOverlay'),
    btnToggleLock: document.getElementById('btnToggleLock'),
    previewStage: document.getElementById('previewStage'),
    obsUrlInput: document.getElementById('obsUrlInput'),
    btnCopyObs: document.getElementById('btnCopyObs'),
    btnResetPos: document.getElementById('btnResetPos'),

    cfgTheme: document.getElementById('cfgTheme'),
    cfgWaveStyle: document.getElementById('cfgWaveStyle'),
    cfgBarCount: document.getElementById('cfgBarCount'),
    cfgSensitivity: document.getElementById('cfgSensitivity'),
    cfgSmoothing: document.getElementById('cfgSmoothing'),
    cfgGlow: document.getElementById('cfgGlow'),
    cfgSharpness: document.getElementById('cfgSharpness'),
    cfgOpacity: document.getElementById('cfgOpacity'),
    cfgScale: document.getElementById('cfgScale'),
    cfgRotateY: document.getElementById('cfgRotateY'),
    cfgRotateZ: document.getElementById('cfgRotateZ'),
    cfgSkewX: document.getElementById('cfgSkewX'),
    cfgPosX: document.getElementById('cfgPosX'),
    cfgPosY: document.getElementById('cfgPosY'),
    cfgShowCover: document.getElementById('cfgShowCover'),
    cfgCoverPosition: document.getElementById('cfgCoverPosition'),
    cfgTimeDisplay: document.getElementById('cfgTimeDisplay'),
    cfgClockPosition: document.getElementById('cfgClockPosition'),
    cfgClockShowDate: document.getElementById('cfgClockShowDate'),
    cfgShowLyrics: document.getElementById('cfgShowLyrics'),
    cfgLyricsPosition: document.getElementById('cfgLyricsPosition'),
    cfgLyricsMode: document.getElementById('cfgLyricsMode'),
    cfgLyricsHighlightColor: document.getElementById('cfgLyricsHighlightColor'),
    cfgLyricsShowPrev: document.getElementById('cfgLyricsShowPrev'),
    cfgLyricsShowNext: document.getElementById('cfgLyricsShowNext'),
    cfgLyricsOffset: document.getElementById('cfgLyricsOffset'),
    cfgAutoHide: document.getElementById('cfgAutoHide'),
    cfgToastMode: document.getElementById('cfgToastMode'),
    cfgShowRequester: document.getElementById('cfgShowRequester'),
    cfgRequesterName: document.getElementById('cfgRequesterName'),

    valBarCount: document.getElementById('valBarCount'),
    valSensitivity: document.getElementById('valSensitivity'),
    valSmoothing: document.getElementById('valSmoothing'),
    valGlow: document.getElementById('valGlow'),
    valSharpness: document.getElementById('valSharpness'),
    valOpacity: document.getElementById('valOpacity'),
    valScale: document.getElementById('valScale'),
    valRotateY: document.getElementById('valRotateY'),
    valRotateZ: document.getElementById('valRotateZ'),
    valSkewX: document.getElementById('valSkewX'),
    valLyricsOffset: document.getElementById('valLyricsOffset'),

    grpBarCount: document.getElementById('grpBarCount'),
    grpCover: document.getElementById('grpCover'),
    grpClock: document.getElementById('grpClock'),
    grpLyrics: document.getElementById('grpLyrics'),
    grpRequester: document.getElementById('grpRequester')
  };

  const PRESETS = {
    tiltSoft:   { scale: 1.00, rotateY: 15, rotateZ: -3.0, skewX: -11 },
    tiltStrong: { scale: 1.05, rotateY: 22, rotateZ: -4.0, skewX: -14 },
    flat:       { scale: 1.00, rotateY: 0,  rotateZ: 0,    skewX: 0 },
    compact:    { scale: 0.82, rotateY: 0,  rotateZ: 0,    skewX: -6 }
  };

  function syncUiFromConfig(c) {
    if (!c) return;
    config = c;

    els.btnToggleOverlay.textContent = c.overlayEnabled ? 'ОВЕРЛЕЙ: ВКЛ' : 'ОВЕРЛЕЙ: ВЫКЛ';
    els.btnToggleLock.textContent = c.clickThrough ? 'ПЕРЕМЕСТИТЬ (CTRL+ALT+L)' : 'ЗАФИКСИРОВАТЬ (CTRL+ALT+L)';
    els.btnToggleLock.classList.toggle('active', !c.clickThrough);

    els.cfgTheme.value = c.theme || 'adaptive';
    els.cfgWaveStyle.value = c.waveStyle || 'harmonics';
    els.cfgBarCount.value = c.barCount ?? 44;
    els.cfgSensitivity.value = c.sensitivity ?? 2.0;
    els.cfgSmoothing.value = c.smoothing ?? 0.73;
    els.cfgGlow.value = c.glowIntensity ?? 1.0;
    els.cfgSharpness.value = c.sharpness ?? 1.15;
    els.cfgOpacity.value = c.opacity ?? 1.0;
    els.cfgScale.value = c.scale ?? 0.74;
    els.cfgRotateY.value = c.rotateY ?? 0;
    els.cfgRotateZ.value = c.rotateZ ?? 0;
    els.cfgSkewX.value = c.skewX ?? 0;
    els.cfgPosX.value = c.posX ?? -118;
    els.cfgPosY.value = c.posY ?? 867;
    els.cfgShowCover.checked = c.showCover !== false;
    els.cfgCoverPosition.value = c.coverPosition || 'left';
    els.cfgTimeDisplay.value = c.timeDisplay === 'track' ? 'track' : 'none';
    els.cfgClockPosition.value = c.clockPosition || 'above';
    els.cfgClockShowDate.checked = c.clockShowDate !== false;
    els.cfgShowLyrics.checked = !!c.showLyrics;
    els.cfgLyricsPosition.value = c.lyricsPosition || 'right';
    els.cfgLyricsMode.value = c.lyricsMode || 'karaoke_flat';
    els.cfgLyricsHighlightColor.value = c.lyricsHighlightColor || 'white';
    els.cfgLyricsShowPrev.checked = c.lyricsShowPrev !== false;
    els.cfgLyricsShowNext.checked = !!c.lyricsShowNext;
    els.cfgLyricsOffset.value = c.lyricsOffsetSec ?? 0.4;
    els.cfgAutoHide.checked = !!c.autoHideWhenPaused;
    els.cfgToastMode.checked = !!c.toastMode;
    els.cfgShowRequester.checked = !!c.showRequester;
    if (document.activeElement !== els.cfgRequesterName) {
      els.cfgRequesterName.value = c.requesterName || '';
    }

    updateValueLabels();
    updateSectionVisibility();
  }

  function updateSectionVisibility() {
    const style = els.cfgWaveStyle.value;
    const usesBars = style === 'ow2-bars' || style === 'mirror-bars' || style === 'pulse-wave' || style === 'harmonics' || style === 'terrain';
    els.grpBarCount.classList.toggle('hidden', !usesBars);
    els.grpCover.classList.toggle('hidden', !els.cfgShowCover.checked);
    els.grpClock.classList.toggle('hidden', els.cfgClockPosition.value === 'none');
    els.grpLyrics.classList.toggle('hidden', !els.cfgShowLyrics.checked);
    els.grpRequester.classList.toggle('hidden', !els.cfgShowRequester.checked);
  }

  function updateValueLabels() {
    els.valBarCount.textContent = els.cfgBarCount.value;
    els.valSensitivity.textContent = Number(els.cfgSensitivity.value).toFixed(2);
    els.valSmoothing.textContent = Number(els.cfgSmoothing.value).toFixed(2);
    els.valGlow.textContent = Number(els.cfgGlow.value).toFixed(1);
    els.valSharpness.textContent = `${Number(els.cfgSharpness.value).toFixed(2)}x`;
    els.valOpacity.textContent = `${Math.round(Number(els.cfgOpacity.value) * 100)}%`;
    els.valScale.textContent = Number(els.cfgScale.value).toFixed(2);
    els.valRotateY.textContent = `${Number(els.cfgRotateY.value).toFixed(1)}°`;
    els.valRotateZ.textContent = `${Number(els.cfgRotateZ.value).toFixed(1)}°`;
    els.valSkewX.textContent = `${Number(els.cfgSkewX.value).toFixed(1)}°`;
    const lOff = Number(els.cfgLyricsOffset.value);
    els.valLyricsOffset.textContent = `${lOff >= 0 ? '+' : ''}${lOff.toFixed(1)}с`;
  }

  function collectConfig() {
    return {
      ...(config || {}),
      theme: els.cfgTheme.value,
      waveStyle: els.cfgWaveStyle.value,
      barCount: parseInt(els.cfgBarCount.value, 10),
      sensitivity: parseFloat(els.cfgSensitivity.value),
      smoothing: parseFloat(els.cfgSmoothing.value),
      glowIntensity: parseFloat(els.cfgGlow.value),
      sharpness: parseFloat(els.cfgSharpness.value),
      opacity: parseFloat(els.cfgOpacity.value),
      scale: parseFloat(els.cfgScale.value),
      rotateY: parseFloat(els.cfgRotateY.value),
      rotateZ: parseFloat(els.cfgRotateZ.value),
      skewX: parseFloat(els.cfgSkewX.value),
      posX: parseInt(els.cfgPosX.value, 10) || 0,
      posY: parseInt(els.cfgPosY.value, 10) || 0,
      showCover: els.cfgShowCover.checked,
      coverPosition: els.cfgCoverPosition.value,
      timeDisplay: els.cfgTimeDisplay.value,
      clockPosition: els.cfgClockPosition.value,
      clockShowDate: els.cfgClockShowDate.checked,
      showLyrics: els.cfgShowLyrics.checked,
      lyricsPosition: els.cfgLyricsPosition.value,
      lyricsMode: els.cfgLyricsMode.value,
      lyricsHighlightColor: els.cfgLyricsHighlightColor.value,
      lyricsShowPrev: els.cfgLyricsShowPrev.checked,
      lyricsShowNext: els.cfgLyricsShowNext.checked,
      lyricsOffsetSec: parseFloat(els.cfgLyricsOffset.value),
      autoHideWhenPaused: els.cfgAutoHide.checked,
      toastMode: els.cfgToastMode.checked,
      showRequester: els.cfgShowRequester.checked,
      requesterName: els.cfgRequesterName.value.trim()
    };
  }

  function pushConfig() {
    updateValueLabels();
    updateSectionVisibility();
    clearTimeout(saveTimer);
    saveTimer = setTimeout(async () => {
      const next = collectConfig();
      config = next;
      try {
        await fetch('/api/config', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(next)
        });
      } catch { }
    }, 35);
  }

  async function triggerAction(name) {
    try {
      await fetch(`/api/action/${name}`, { method: 'POST' });
      const res = await fetch('/api/config');
      const data = await res.json();
      syncUiFromConfig(data.config);
    } catch { }
  }

  // Wire inputs
  [
    els.cfgTheme, els.cfgWaveStyle, els.cfgBarCount, els.cfgSensitivity,
    els.cfgSmoothing, els.cfgGlow, els.cfgSharpness, els.cfgOpacity, els.cfgScale,
    els.cfgRotateY, els.cfgRotateZ, els.cfgSkewX, els.cfgPosX, els.cfgPosY,
    els.cfgShowCover, els.cfgCoverPosition, els.cfgTimeDisplay, els.cfgClockPosition,
    els.cfgClockShowDate, els.cfgShowLyrics, els.cfgLyricsPosition,
    els.cfgLyricsMode, els.cfgLyricsHighlightColor, els.cfgLyricsShowPrev,
    els.cfgLyricsShowNext, els.cfgLyricsOffset, els.cfgAutoHide, els.cfgToastMode,
    els.cfgShowRequester, els.cfgRequesterName
  ].forEach((el) => {
    el.addEventListener('input', pushConfig);
    el.addEventListener('change', pushConfig);
  });

  els.btnToggleOverlay.addEventListener('click', () => triggerAction('toggle-overlay'));
  els.btnToggleLock.addEventListener('click', () => triggerAction('toggle-lock'));
  els.btnResetPos.addEventListener('click', () => triggerAction('reset-pos'));
  els.btnPrev.addEventListener('click', () => triggerAction('prev'));
  els.btnPlayPause.addEventListener('click', () => triggerAction('playpause'));
  els.btnNext.addEventListener('click', () => triggerAction('next'));

  els.btnCopyObs.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(els.obsUrlInput.value);
      const old = els.btnCopyObs.textContent;
      els.btnCopyObs.textContent = 'Скопировано!';
      setTimeout(() => { els.btnCopyObs.textContent = old; }, 1400);
    } catch { }
  });

  // Preview background switcher
  document.querySelectorAll('.bg-switches .chip').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.bg-switches .chip').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      els.previewStage.className = `preview-stage bg-${btn.dataset.bg}`;
    });
  });

  // 3D Presets
  document.querySelectorAll('[data-preset]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const p = PRESETS[btn.dataset.preset];
      if (!p || !config) return;
      Object.assign(config, p);
      syncUiFromConfig(config);
      pushConfig();
    });
  });

  // Initial load + live status over WebSocket
  async function init() {
    try {
      const res = await fetch('/api/config');
      const data = await res.json();
      els.obsUrlInput.value = data.obsUrl;
      syncUiFromConfig(data.config);
    } catch { }

    connectWs();
  }

  function connectWs() {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    const ws = new WebSocket(`${proto}//${location.host}/ws`);
    ws.onmessage = (e) => {
      try {
        const data = JSON.parse(e.data);
        const m = data.media || {};
        els.audioDot.classList.toggle('live', data.audioActive || m.isPlaying);
        els.npTrack.textContent = m.title
          ? (m.artist ? `${m.title} — ${m.artist}` : m.title)
          : 'Ожидание музыки...';
        els.npSource.textContent = m.sourceApp
          ? `Источник: ${m.sourceApp}${m.isPlaying ? ' · Играет' : ' · Пауза'}`
          : (data.audioActive ? 'Системный звук активен (WASAPI)' : 'Запустите Spotify или YouTube');

        if (data.config && document.activeElement.tagName !== 'INPUT') {
          // Keep lock/overlay toggle & dragged X/Y in sync if changed by hotkeys or dragging
          if (config && (config.posX !== data.config.posX || config.posY !== data.config.posY || config.clickThrough !== data.config.clickThrough || config.overlayEnabled !== data.config.overlayEnabled)) {
            syncUiFromConfig(data.config);
          }
        }
      } catch { }
    };
    ws.onclose = () => setTimeout(connectWs, 1200);
    ws.onerror = () => { try { ws.close(); } catch { } };
  }

  init();
})();
