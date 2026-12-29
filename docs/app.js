// ChargeHold v1.5.0 Interactive Mockup, Live Stats & Theme Engine

let currentThreshold = 80;
let isTravelMode = false;

const THEME_STORAGE_KEY = 'chargehold-theme';
let webTheme = localStorage.getItem(THEME_STORAGE_KEY) || 'dark';

function initTheme() {
  applyWebTheme(webTheme);
  const darkQuery = window.matchMedia('(prefers-color-scheme: dark)');
  if (darkQuery.addEventListener) {
    darkQuery.addEventListener('change', () => {
      if (webTheme === 'auto') applyWebTheme('auto');
    });
  }
}

function applyWebTheme(mode) {
  webTheme = mode;
  const iconEl = document.getElementById('theme-icon');

  if (mode === 'light') {
    document.documentElement.setAttribute('data-theme', 'light');
    if (iconEl) iconEl.textContent = '☀️';
  } else if (mode === 'dark') {
    document.documentElement.setAttribute('data-theme', 'dark');
    if (iconEl) iconEl.textContent = '🌙';
  } else {
    const prefersDark = window.matchMedia('(prefers-color-scheme: dark)').matches;
    document.documentElement.setAttribute('data-theme', prefersDark ? 'dark' : 'light');
    if (iconEl) iconEl.textContent = '🌓';
  }
  renderDemoChart();
}

function cycleWebTheme() {
  const next = webTheme === 'dark' ? 'light' : webTheme === 'light' ? 'auto' : 'dark';
  localStorage.setItem(THEME_STORAGE_KEY, next);
  applyWebTheme(next);
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', initTheme);
} else {
  initTheme();
}

// Switch Mockup Dashboard vs Settings & Advanced Tab
function switchDemoTab(tab) {
  const dashBtn = document.getElementById('demo-nav-dashboard');
  const setBtn = document.getElementById('demo-nav-settings');
  const dashPanel = document.getElementById('demo-panel-dashboard');
  const setPanel = document.getElementById('demo-panel-settings');

  if (tab === 'Settings') {
    dashBtn?.classList.remove('active');
    setBtn?.classList.add('active');
    if (dashPanel) dashPanel.style.display = 'none';
    if (setPanel) setPanel.style.display = 'flex';
  } else {
    setBtn?.classList.remove('active');
    dashBtn?.classList.add('active');
    if (setPanel) setPanel.style.display = 'none';
    if (dashPanel) dashPanel.style.display = 'flex';
    renderDemoChart();
  }
}

function applyDemoPreset(percentage, label) {
  currentThreshold = percentage;

  [80, 85, 100].forEach(p => {
    const card = document.getElementById(`preset-card-${p}`);
    const badge = document.getElementById(`badge-${p}`);
    const btn = document.getElementById(`btn-${p}`);

    if (!card || !badge || !btn) return;
    if (p === percentage) {
      card.classList.add('active');
      badge.style.display = 'inline-block';
      btn.textContent = 'Active';
      btn.classList.add('primary');
    } else {
      card.classList.remove('active');
      badge.style.display = 'none';
      btn.textContent = 'Apply';
      btn.classList.remove('primary');
    }
  });

  const percentEl = document.getElementById('demo-percent');
  const progressFill = document.getElementById('demo-progress-fill');
  const activeTitle = document.getElementById('demo-active-title');
  const statusDesc = document.getElementById('demo-status-desc');
  const feedback = document.getElementById('demo-feedback');
  const telemetryRate = document.getElementById('demo-telemetry-rate');

  const simPercent = percentage === 100 ? 100 : percentage - 1;
  if (percentEl) percentEl.textContent = simPercent;
  if (progressFill) progressFill.style.width = `${simPercent}%`;
  if (activeTitle) activeTitle.textContent = `Active: ${label}`;

  if (percentage === 100) {
    if (statusDesc) statusDesc.textContent = 'Fully Charged (100%) • AC Connected';
    if (telemetryRate) telemetryRate.textContent = '⚡ Trickle Idle (0.2 W)';
  } else {
    if (statusDesc) statusDesc.textContent = `Plugged in • Charge held at ${percentage}%`;
    if (telemetryRate) telemetryRate.textContent = '⚡ AC Passthrough (0.0 W)';
  }

  if (feedback) {
    feedback.textContent = `Saved ${percentage}% limit!`;
    setTimeout(() => { feedback.textContent = 'Ready'; }, 2400);
  }

  if (isTravelMode && percentage < 100) {
    isTravelMode = false;
    updateTravelButton();
  }
  renderDemoChart();
}

function toggleDemoTravel() {
  isTravelMode = !isTravelMode;
  updateTravelButton();

  if (isTravelMode) {
    applyDemoPreset(100, 'Full Capacity (100%)');
    const fb = document.getElementById('demo-feedback');
    if (fb) fb.textContent = 'Travel Mode active';
  } else {
    applyDemoPreset(80, 'Battery Health (80%)');
    const fb = document.getElementById('demo-feedback');
    if (fb) fb.textContent = 'Restored 80% limit';
  }
}

function updateTravelButton() {
  const travelBtn = document.getElementById('demo-travel-btn');
  if (!travelBtn) return;
  if (isTravelMode) {
    travelBtn.textContent = 'Active (Cancel)';
    travelBtn.classList.add('active');
  } else {
    travelBtn.textContent = 'Top Up';
    travelBtn.classList.remove('active');
  }
}

// Live Mockup Telemetry Graph
let demoGraphMode = 'Watts';
let demoDataWatts = [];
let demoDataPercent = [];
const MAX_DEMO_POINTS = 28;

function initDemoGraphData() {
  demoDataWatts = [];
  demoDataPercent = [];
  for (let i = 0; i < MAX_DEMO_POINTS; i++) {
    const t = i / MAX_DEMO_POINTS;
    const w = 18 * Math.sin(t * 3.4) + (Math.random() * 3.5 - 1.75);
    demoDataWatts.push(Math.round(w * 10) / 10);
    demoDataPercent.push(Math.round(72 + (i / MAX_DEMO_POINTS) * 7));
  }
}

function setDemoGraphMode(mode) {
  demoGraphMode = mode;
  document.getElementById('demo-tab-watts')?.classList.toggle('active', mode === 'Watts');
  document.getElementById('demo-tab-percent')?.classList.toggle('active', mode !== 'Watts');
  const sub = document.getElementById('demo-graph-sub');
  if (sub) sub.textContent = mode === 'Watts' ? 'Live Power Flow (Watts)' : 'Battery Level (%)';
  renderDemoChart();
}

function renderDemoChart() {
  const canvas = document.getElementById('demo-telemetry-canvas');
  if (!canvas) return;
  const ctx = canvas.getContext('2d');
  if (!ctx) return;

  const isLight = document.documentElement.getAttribute('data-theme') === 'light';
  const w = canvas.width;
  const h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const padLeft = 34;
  const padRight = 10;
  const padTop = 12;
  const padBottom = 16;
  const plotW = w - padLeft - padRight;
  const plotH = h - padTop - padBottom;

  ctx.font = '9px Plus Jakarta Sans, Segoe UI, sans-serif';
  const labelColor = isLight ? 'rgba(71, 85, 105, 0.8)' : 'rgba(148, 163, 184, 0.75)';
  const gridColor = isLight ? 'rgba(15, 23, 42, 0.08)' : 'rgba(255, 255, 255, 0.06)';
  ctx.fillStyle = labelColor;

  if (demoGraphMode === 'Watts') {
    const maxW = 40;
    const minW = -25;
    const range = maxW - minW;
    const zeroY = padTop + ((maxW - 0) / range) * plotH;

    ctx.strokeStyle = 'rgba(16, 185, 129, 0.45)';
    ctx.setLineDash([4, 4]);
    ctx.beginPath();
    ctx.moveTo(padLeft, zeroY);
    ctx.lineTo(padLeft + plotW, zeroY);
    ctx.stroke();
    ctx.setLineDash([]);
    ctx.fillText('0W', padLeft - 20, zeroY + 3);

    ctx.strokeStyle = gridColor;
    const topY = padTop + ((maxW - 30) / range) * plotH;
    ctx.beginPath(); ctx.moveTo(padLeft, topY); ctx.lineTo(padLeft + plotW, topY); ctx.stroke();
    ctx.fillText('+30W', padLeft - 28, topY + 3);

    const pts = demoDataWatts.map((val, idx) => ({
      x: padLeft + (idx / (demoDataWatts.length - 1)) * plotW,
      y: Math.min(Math.max(padTop + ((maxW - val) / range) * plotH, padTop), padTop + plotH),
      val
    }));

    const grad = ctx.createLinearGradient(0, padTop, 0, padTop + plotH);
    grad.addColorStop(0, 'rgba(16, 185, 129, 0.30)');
    grad.addColorStop(0.55, 'rgba(16, 185, 129, 0.04)');
    grad.addColorStop(1, 'rgba(245, 158, 11, 0.22)');

    ctx.fillStyle = grad;
    ctx.beginPath();
    ctx.moveTo(pts[0].x, zeroY);
    pts.forEach(p => ctx.lineTo(p.x, p.y));
    ctx.lineTo(pts[pts.length - 1].x, zeroY);
    ctx.closePath();
    ctx.fill();

    ctx.lineWidth = 1.8;
    for (let i = 0; i < pts.length - 1; i++) {
      ctx.strokeStyle = pts[i + 1].val >= 0 ? '#10b981' : '#f59e0b';
      ctx.beginPath();
      ctx.moveTo(pts[i].x, pts[i].y);
      ctx.lineTo(pts[i + 1].x, pts[i + 1].y);
      ctx.stroke();
    }

    const last = pts[pts.length - 1];
    ctx.fillStyle = last.val >= 0 ? '#10b981' : '#f59e0b';
    ctx.beginPath();
    ctx.arc(last.x, last.y, 3, 0, Math.PI * 2);
    ctx.fill();
  } else {
    [100, 75, 50].forEach(p => {
      const gy = padTop + ((100 - p) / 100) * plotH;
      ctx.strokeStyle = gridColor;
      ctx.beginPath(); ctx.moveTo(padLeft, gy); ctx.lineTo(padLeft + plotW, gy); ctx.stroke();
      ctx.fillText(`${p}%`, padLeft - 24, gy + 3);
    });

    const thY = padTop + ((100 - currentThreshold) / 100) * plotH;
    ctx.strokeStyle = 'rgba(16, 185, 129, 0.75)';
    ctx.setLineDash([4, 4]);
    ctx.beginPath(); ctx.moveTo(padLeft, thY); ctx.lineTo(padLeft + plotW, thY); ctx.stroke();
    ctx.setLineDash([]);
    ctx.fillStyle = '#10b981';
    ctx.fillText(`${currentThreshold}% Limit`, padLeft + plotW - 46, Math.max(padTop + 8, thY - 4));

    const pts = demoDataPercent.map((val, idx) => ({
      x: padLeft + (idx / (demoDataPercent.length - 1)) * plotW,
      y: padTop + ((100 - val) / 100) * plotH
    }));

    const grad = ctx.createLinearGradient(0, padTop, 0, padTop + plotH);
    grad.addColorStop(0, 'rgba(16, 185, 129, 0.30)');
    grad.addColorStop(1, 'rgba(16, 185, 129, 0.02)');
    ctx.fillStyle = grad;
    ctx.beginPath();
    ctx.moveTo(pts[0].x, padTop + plotH);
    pts.forEach(p => ctx.lineTo(p.x, p.y));
    ctx.lineTo(pts[pts.length - 1].x, padTop + plotH);
    ctx.closePath();
    ctx.fill();

    ctx.strokeStyle = '#10b981';
    ctx.lineWidth = 1.8;
    ctx.beginPath();
    ctx.moveTo(pts[0].x, pts[0].y);
    pts.forEach(p => ctx.lineTo(p.x, p.y));
    ctx.stroke();
  }
}

async function loadDownloadStats() {
  const barsContainer = document.getElementById('download-history-bars');
  const breakdownEl = document.getElementById('dl-breakdown-summary');
  if (!barsContainer) return;

  try {
    const resp = await fetch('data/download-stats.json', { cache: 'no-cache' });
    if (!resp.ok) return;
    const data = await resp.json();

    if (breakdownEl && data.breakdown) {
      const { installer = 0, portable = 0, zip = 0 } = data.breakdown;
      breakdownEl.textContent = `Setup .exe: ${installer.toLocaleString()} • Portable: ${portable.toLocaleString()} • Zip: ${zip.toLocaleString()}`;
    }

    const history = Array.isArray(data.dailyHistory) ? data.dailyHistory.slice(-14) : [];
    barsContainer.replaceChildren();
    if (history.length === 0) return;

    const maxDelta = Math.max(1, ...history.map(item => Number(item.delta) || 0));
    history.forEach(item => {
      const col = document.createElement('div');
      col.className = 'dl-bar-col';

      const fill = document.createElement('div');
      const val = Number(item.delta) || 0;
      const pct = item.isBaseline ? 18 : Math.max(8, Math.round((val / maxDelta) * 100));
      fill.className = item.isBaseline ? 'dl-bar-fill baseline' : 'dl-bar-fill';
      fill.style.height = `${pct}%`;
      fill.title = item.isBaseline
        ? `${item.date}: Baseline (${Number(item.total).toLocaleString()} total)`
        : `${item.date}: +${val.toLocaleString()} downloads (${Number(item.total).toLocaleString()} total)`;

      const label = document.createElement('span');
      label.className = 'dl-bar-date';
      label.textContent = String(item.date || '').slice(5);

      col.appendChild(fill);
      col.appendChild(label);
      barsContainer.appendChild(col);
    });
  } catch {
    if (breakdownEl) breakdownEl.textContent = 'Stats synced nightly from GitHub Releases';
  }
}

initDemoGraphData();
if (typeof window !== 'undefined') {
  window.addEventListener('load', () => {
    renderDemoChart();
    loadDownloadStats();
    setInterval(() => {
      if (demoDataWatts.length > 0) {
        const last = demoDataWatts[demoDataWatts.length - 1];
        const next = Math.max(-24, Math.min(40, last + (Math.random() * 5.5 - 2.75)));
        demoDataWatts.shift();
        demoDataWatts.push(Math.round(next * 10) / 10);

        const flowEl = document.getElementById('demo-graph-flow');
        if (flowEl) {
          flowEl.textContent = next >= 0 ? `+${next.toFixed(1)} W` : `${next.toFixed(1)} W`;
          flowEl.style.color = next >= 0 ? '#10b981' : '#f59e0b';
        }
        renderDemoChart();
      }
    }, 2600);
  });
}
