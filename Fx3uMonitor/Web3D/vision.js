const dom = {
  wsBadge: document.getElementById('ws-badge'),
  modelUrl: document.getElementById('model-url'),
  btnStartCam: document.getElementById('btn-start-cam'),
  btnLoadOnly: document.getElementById('btn-load-only'),
  btnStopCam: document.getElementById('btn-stop-cam'),
  previewBox: document.getElementById('preview-box'),
  previewPlaceholder: document.getElementById('preview-placeholder'),
  fileInput: document.getElementById('file-input'),
  thresholdSlider: document.getElementById('threshold-slider'),
  thresholdVal: document.getElementById('threshold-val'),
  modelStatus: document.getElementById('model-status'),
  resultClass: document.getElementById('result-class'),
  resultConf: document.getElementById('result-conf'),
  lampIndicator: document.getElementById('lamp-indicator'),
  lampText: document.getElementById('lamp-text'),
  pctYellow: document.getElementById('pct-yellow'),
  pctSilver: document.getElementById('pct-silver'),
  pctNull: document.getElementById('pct-null'),
  barYellow: document.getElementById('bar-yellow'),
  barSilver: document.getElementById('bar-silver'),
  barNull: document.getElementById('bar-null'),
  simYellow: document.getElementById('sim-yellow'),
  simSilver: document.getElementById('sim-silver'),
  simNull: document.getElementById('sim-null'),
  btnAddYellow: document.getElementById('btn-add-yellow'),
  btnAddSilver: document.getElementById('btn-add-silver'),
  btnClearChute: document.getElementById('btn-clear-chute'),
  chuteCount: document.getElementById('chute-count'),
  chuteList: document.getElementById('chute-list')
};

let model = null;
let webcam = null;
let isWebcamRunning = false;
let rafId = null;
let ws = null;
let lastSentClass = null;
let lastSentTime = 0;

function getWsUrl() {
  const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
  return location.host ? `${proto}//${location.host}/ws` : 'ws://localhost:18765/ws';
}

function connectWs() {
  if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) {
    return;
  }

  const socket = new WebSocket(getWsUrl());
  ws = socket;

  socket.onopen = () => {
    dom.wsBadge.textContent = 'WS 已連線';
    dom.wsBadge.className = 'badge badge-ok';
  };

  socket.onclose = () => {
    dom.wsBadge.textContent = 'WS 離線';
    dom.wsBadge.className = 'badge badge-err';
    setTimeout(connectWs, 1500);
  };

  socket.onmessage = (event) => {
    try {
      const msg = JSON.parse(event.data);
      if (msg.type === 'state' && Array.isArray(msg.chuteWorkpieces)) {
        renderChuteList(msg.chuteWorkpieces);
      }
    } catch {
      // Ignore malformed messages
    }
  };
}

function sendWs(payload) {
  if (ws && ws.readyState === WebSocket.OPEN) {
    ws.send(JSON.stringify(payload));
  }
}

function normalizeModelBaseUrl(rawUrl) {
  let url = (rawUrl || '').trim();
  if (!url) {
    url = 'https://teachablemachine.withgoogle.com/models/f3veYD1HJ/';
  }
  if (!url.endsWith('/')) {
    url += '/';
  }
  return url;
}

async function ensureModelLoaded() {
  if (!window.tmImage) {
    throw new Error('Teachable Machine 函式庫尚未載入，請確認網路連線。');
  }
  const baseUrl = normalizeModelBaseUrl(dom.modelUrl.value);
  dom.modelStatus.textContent = `載入模型中：${baseUrl} ...`;
  model = await window.tmImage.load(`${baseUrl}model.json`, `${baseUrl}metadata.json`);
  const labels = model.getClassLabels ? model.getClassLabels().join(', ') : '已載入';
  dom.modelStatus.textContent = `模型載入成功（類別：${labels}）`;
  return model;
}

function normalizeClassName(name) {
  const lower = String(name || '').trim().toLowerCase();
  if (lower === 'yellow') return 'Yellow';
  if (lower === 'silver') return 'Silver';
  return 'NULL';
}

function updatePredictionUi(predictions, source = 'camera') {
  const threshold = Number(dom.thresholdSlider.value) / 100;
  let probYellow = 0;
  let probSilver = 0;
  let probNull = 0;
  let topLabel = 'NULL';
  let topProb = 0;

  for (const p of predictions) {
    const cls = normalizeClassName(p.className);
    if (cls === 'Yellow') probYellow = p.probability;
    else if (cls === 'Silver') probSilver = p.probability;
    else probNull = Math.max(probNull, p.probability);

    if (p.probability > topProb) {
      topProb = p.probability;
      topLabel = cls;
    }
  }

  const effectiveClass = topProb >= threshold ? topLabel : 'NULL';

  dom.pctYellow.textContent = `${(probYellow * 100).toFixed(1)}%`;
  dom.pctSilver.textContent = `${(probSilver * 100).toFixed(1)}%`;
  dom.pctNull.textContent = `${(probNull * 100).toFixed(1)}%`;
  dom.barYellow.style.width = `${(probYellow * 100).toFixed(1)}%`;
  dom.barSilver.style.width = `${(probSilver * 100).toFixed(1)}%`;
  dom.barNull.style.width = `${(probNull * 100).toFixed(1)}%`;

  applyResultDisplay(effectiveClass, topProb, source);
}

function applyResultDisplay(label, confidence, source) {
  dom.resultClass.textContent = label;
  dom.resultConf.textContent = `信心度：${(confidence * 100).toFixed(1)}%（來源：${source}）`;

  if (label === 'Yellow') {
    dom.lampIndicator.className = 'lamp-indicator lamp-yellow';
    dom.lampText.textContent = '亮黃燈 (Y16=ON, Y15=OFF)';
  } else if (label === 'Silver') {
    dom.lampIndicator.className = 'lamp-indicator lamp-red';
    dom.lampText.textContent = '亮紅燈 (Y15=ON, Y16=OFF)';
  } else {
    dom.lampIndicator.className = 'lamp-indicator';
    dom.lampText.textContent = '不亮燈 (Y15=OFF, Y16=OFF)';
  }

  const now = Date.now();
  if (label !== lastSentClass || now - lastSentTime >= 250) {
    lastSentClass = label;
    lastSentTime = now;
    sendWs({
      type: 'visionResult',
      label,
      confidence,
      source
    });
  }
}

async function startWebcam() {
  try {
    await ensureModelLoaded();
    stopWebcam();

    webcam = new window.tmImage.Webcam(320, 240, true);
    await webcam.setup();
    await webcam.play();

    dom.previewBox.innerHTML = '';
    dom.previewBox.appendChild(webcam.canvas);
    isWebcamRunning = true;
    dom.modelStatus.textContent = '攝影機辨識運行中...';
    loop();
  } catch (err) {
    dom.modelStatus.textContent = `啟動失敗：${err?.message || err}`;
  }
}

function stopWebcam() {
  isWebcamRunning = false;
  if (rafId !== null) {
    cancelAnimationFrame(rafId);
    rafId = null;
  }
  if (webcam) {
    try {
      webcam.stop();
    } catch {
      // Ignore stop errors
    }
    webcam = null;
  }
}

async function loop() {
  if (!isWebcamRunning || !webcam || !model) {
    return;
  }
  webcam.update();
  const prediction = await model.predict(webcam.canvas);
  updatePredictionUi(prediction, 'camera');
  rafId = requestAnimationFrame(loop);
}

async function predictImageFile(file) {
  if (!file) return;
  try {
    if (!model) {
      await ensureModelLoaded();
    }
    stopWebcam();

    const img = new Image();
    img.onload = async () => {
      dom.previewBox.innerHTML = '';
      dom.previewBox.appendChild(img);
      const prediction = await model.predict(img);
      updatePredictionUi(prediction, 'image');
    };
    img.src = URL.createObjectURL(file);
  } catch (err) {
    dom.modelStatus.textContent = `圖片辨識失敗：${err?.message || err}`;
  }
}

function renderChuteList(items) {
  dom.chuteCount.textContent = String(items.length);
  dom.chuteList.innerHTML = '';
  for (const item of items) {
    const chip = document.createElement('span');
    chip.className = `chute-chip ${item === 'Yellow' ? 'chip-yellow' : 'chip-silver'}`;
    chip.textContent = item === 'Yellow' ? 'Yellow 黃色工件' : 'Silver 銀色工件';
    dom.chuteList.appendChild(chip);
  }
}

function simulateClass(label) {
  const preds = [
    { className: 'Yellow', probability: label === 'Yellow' ? 1.0 : 0.0 },
    { className: 'Silver', probability: label === 'Silver' ? 1.0 : 0.0 },
    { className: 'NULL', probability: label === 'NULL' ? 1.0 : 0.0 }
  ];
  updatePredictionUi(preds, 'manual');
}

dom.thresholdSlider.addEventListener('input', () => {
  dom.thresholdVal.textContent = dom.thresholdSlider.value;
});

dom.btnStartCam.addEventListener('click', startWebcam);
dom.btnLoadOnly.addEventListener('click', async () => {
  try {
    await ensureModelLoaded();
  } catch (err) {
    dom.modelStatus.textContent = `載入失敗：${err?.message || err}`;
  }
});
dom.btnStopCam.addEventListener('click', () => {
  stopWebcam();
  dom.previewBox.innerHTML = '';
  dom.previewBox.appendChild(dom.previewPlaceholder);
  dom.modelStatus.textContent = '攝影機已停止。';
});
dom.fileInput.addEventListener('change', (e) => {
  const file = e.target.files?.[0];
  predictImageFile(file);
});

dom.simYellow.addEventListener('click', () => simulateClass('Yellow'));
dom.simSilver.addEventListener('click', () => simulateClass('Silver'));
dom.simNull.addEventListener('click', () => simulateClass('NULL'));

dom.btnAddYellow.addEventListener('click', () => sendWs({ type: 'chuteAction', action: 'add', material: 'Yellow' }));
dom.btnAddSilver.addEventListener('click', () => sendWs({ type: 'chuteAction', action: 'add', material: 'Silver' }));
dom.btnClearChute.addEventListener('click', () => sendWs({ type: 'chuteAction', action: 'clear' }));

connectWs();
