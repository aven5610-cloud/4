import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

// ---------------------------------------------------------------------------
// PLC State Model (strictly updated from WebSocket frames; zero fake timers)
// ---------------------------------------------------------------------------
const plcState = {
  connected: false,
  x: new Array(16).fill(false),
  y: new Array(16).fill(false),
  step: 0,
  stepPhase: '等待連線',
  mode: '--',
  material: 'None',
  counts: { plastic: 0, metal: 0, total: 0 },
  isEmsTriggered: false,
  isAtHome: false,
  visionClass: 'NULL',
  visionConfidence: 0,
  chuteWorkpieces: [],
  timestampMs: 0,
};

// ---------------------------------------------------------------------------
// DOM References
// ---------------------------------------------------------------------------
const dom = {
  viewport: document.getElementById('viewport'),
  emsBanner: document.getElementById('ems-banner'),
  emsLockTag: document.getElementById('ems-lock-tag'),
  wsBadge: document.getElementById('ws-badge'),
  btnReconnect: document.getElementById('btn-reconnect'),
  hudMode: document.getElementById('hud-mode'),
  hudHome: document.getElementById('hud-home'),
  hudStep: document.getElementById('hud-step'),
  hudMaterial: document.getElementById('hud-material'),
  countPlastic: document.getElementById('count-plastic'),
  countMetal: document.getElementById('count-metal'),
  countTotal: document.getElementById('count-total'),
  lampRl: document.getElementById('lamp-rl'),
  lampYl: document.getElementById('lamp-yl'),
  lampGl: document.getElementById('lamp-gl'),
  senP0: document.getElementById('sen-p0'),
  senP1: document.getElementById('sen-p1'),
  senS0: document.getElementById('sen-s0'),
  senS1: document.getElementById('sen-s1'),
  senA0: document.getElementById('sen-a0'),
  senA1: document.getElementById('sen-a1'),
  senB0: document.getElementById('sen-b0'),
  senB1: document.getElementById('sen-b1'),
  senC0: document.getElementById('sen-c0'),
  senC1: document.getElementById('sen-c1'),
  forceFeedback: document.getElementById('force-feedback'),
  yButtons: Array.from(document.querySelectorAll('.y-btn')),
  camIso: document.getElementById('cam-iso'),
  camTop: document.getElementById('cam-top'),
  camFront: document.getElementById('cam-front'),
  hudVision: document.getElementById('hud-vision'),
  hudChuteCount: document.getElementById('hud-chute-count'),
  btnChuteYellow: document.getElementById('btn-chute-yellow'),
  btnChuteSilver: document.getElementById('btn-chute-silver'),
  btnChuteClear: document.getElementById('btn-chute-clear'),
};

// ---------------------------------------------------------------------------
// Three.js Scene Setup
// ---------------------------------------------------------------------------
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x0b111b);
scene.fog = new THREE.Fog(0x0b111b, 12, 28);

const camera = new THREE.PerspectiveCamera(
  45,
  window.innerWidth / window.innerHeight,
  0.1,
  100
);
camera.position.set(5.4, 4.8, 5.8);

const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.setSize(window.innerWidth, window.innerHeight);
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
dom.viewport.appendChild(renderer.domElement);

const controls = new OrbitControls(camera, renderer.domElement);
controls.enableDamping = true;
controls.dampingFactor = 0.08;
controls.target.set(0, 0.55, 0);
controls.minDistance = 2.5;
controls.maxDistance = 16;
controls.maxPolarAngle = Math.PI * 0.49;

// Lighting
const ambientLight = new THREE.AmbientLight(0xdbeafe, 0.75);
scene.add(ambientLight);

const keyLight = new THREE.DirectionalLight(0xffffff, 1.35);
keyLight.position.set(6, 9, 5);
keyLight.castShadow = true;
keyLight.shadow.mapSize.set(1024, 1024);
keyLight.shadow.camera.near = 1;
keyLight.shadow.camera.far = 25;
keyLight.shadow.camera.left = -5;
keyLight.shadow.camera.right = 5;
keyLight.shadow.camera.top = 5;
keyLight.shadow.camera.bottom = -5;
scene.add(keyLight);

const fillLight = new THREE.DirectionalLight(0x38bdf8, 0.45);
fillLight.position.set(-5, 4, -4);
scene.add(fillLight);

// Grid floor
const grid = new THREE.GridHelper(18, 24, 0x1e3a5f, 0x132033);
grid.position.y = -0.9;
scene.add(grid);

// ---------------------------------------------------------------------------
// Shared Materials
// ---------------------------------------------------------------------------
const matAlum = new THREE.MeshStandardMaterial({ color: 0x94a3b8, metalness: 0.65, roughness: 0.35 });
const matDarkSteel = new THREE.MeshStandardMaterial({ color: 0x1e293b, metalness: 0.55, roughness: 0.45 });
const matBlackPusher = new THREE.MeshStandardMaterial({ color: 0x111827, metalness: 0.4, roughness: 0.5 });
const matChrome = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, metalness: 0.85, roughness: 0.18 });
const matOrangeAccent = new THREE.MeshStandardMaterial({ color: 0xf97316, metalness: 0.25, roughness: 0.45 });

const matPlasticWorkpiece = new THREE.MeshStandardMaterial({ color: 0xe11d48, metalness: 0.1, roughness: 0.35 });
const matMetalWorkpiece = new THREE.MeshStandardMaterial({ color: 0x475569, metalness: 0.85, roughness: 0.25 });
const matYellowWorkpiece = new THREE.MeshStandardMaterial({ color: 0xeab308, metalness: 0.12, roughness: 0.32 });
const matSilverWorkpiece = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, metalness: 0.88, roughness: 0.2 });

function makeLedMaterial(offColor = 0x1e293b) {
  return new THREE.MeshStandardMaterial({
    color: offColor,
    emissive: 0x000000,
    emissiveIntensity: 0,
    roughness: 0.3,
  });
}

// ---------------------------------------------------------------------------
// Machine Base & Aluminum Frame
// ---------------------------------------------------------------------------
const machineGroup = new THREE.Group();
scene.add(machineGroup);

const tableBase = new THREE.Mesh(new THREE.BoxGeometry(6.2, 0.28, 5.4), matDarkSteel);
tableBase.position.set(0, 0, 0);
tableBase.receiveShadow = true;
tableBase.castShadow = true;
machineGroup.add(tableBase);

// Four machine legs
for (const [lx, lz] of [[-2.8, -2.4], [2.8, -2.4], [-2.8, 2.4], [2.8, 2.4]]) {
  const leg = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.9, 0.22), matAlum);
  leg.position.set(lx, -0.59, lz);
  leg.castShadow = true;
  machineGroup.add(leg);
}

// Gantry columns for Station 1 (+X) and Station 2 (-Z)
const st1Pillar = new THREE.Mesh(new THREE.BoxGeometry(0.18, 1.9, 0.18), matAlum);
st1Pillar.position.set(2.05, 1.05, 0);
st1Pillar.castShadow = true;
machineGroup.add(st1Pillar);

const st1Arm = new THREE.Mesh(new THREE.BoxGeometry(1.1, 0.16, 0.22), matAlum);
st1Arm.position.set(1.58, 1.92, 0);
st1Arm.castShadow = true;
machineGroup.add(st1Arm);

const st2Pillar = new THREE.Mesh(new THREE.BoxGeometry(0.18, 2.05, 0.18), matAlum);
st2Pillar.position.set(0, 1.12, -2.05);
st2Pillar.castShadow = true;
machineGroup.add(st2Pillar);

const st2Arm = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.16, 1.1), matAlum);
st2Arm.position.set(0, 2.06, -1.58);
st2Arm.castShadow = true;
machineGroup.add(st2Arm);

// ---------------------------------------------------------------------------
// 4-Station Indexing Turntable (Y6 motor, X6 s0 sensor)
// ---------------------------------------------------------------------------
const turntablePivot = new THREE.Group();
turntablePivot.position.set(0, 0.22, 0);
machineGroup.add(turntablePivot);

const discMesh = new THREE.Mesh(new THREE.CylinderGeometry(1.62, 1.66, 0.14, 48), matAlum);
discMesh.castShadow = true;
discMesh.receiveShadow = true;
turntablePivot.add(discMesh);

const hubMesh = new THREE.Mesh(new THREE.CylinderGeometry(0.32, 0.36, 0.22, 24), matDarkSteel);
hubMesh.position.y = 0.1;
turntablePivot.add(hubMesh);

// Turntable motor & s0 positioning rings
const turntableMotorRingMat = makeLedMaterial(0x334155);
const turntableMotorRing = new THREE.Mesh(new THREE.TorusGeometry(0.38, 0.03, 12, 32), turntableMotorRingMat);
turntableMotorRing.rotation.x = Math.PI / 2;
turntableMotorRing.position.y = 0.09;
turntablePivot.add(turntableMotorRing);

const s0RingMat = makeLedMaterial(0x1e293b);
const s0Ring = new THREE.Mesh(new THREE.TorusGeometry(1.68, 0.025, 10, 48), s0RingMat);
s0Ring.rotation.x = Math.PI / 2;
s0Ring.position.set(0, 0.16, 0);
machineGroup.add(s0Ring);

// 4 Nest pockets on the turntable at 0, 90, 180, 270 deg
const nestRadius = 1.15;
for (let i = 0; i < 4; i++) {
  const angle = (i * Math.PI) / 2;
  const nest = new THREE.Mesh(new THREE.BoxGeometry(0.46, 0.04, 0.46), matDarkSteel);
  nest.position.set(Math.sin(angle) * nestRadius, 0.08, Math.cos(angle) * nestRadius);
  nest.rotation.y = angle;
  turntablePivot.add(nest);
}

// ---------------------------------------------------------------------------
// Station 0 (+Z): Feed Chute (入料槽) & Material Sensing (p0 = X10, s1 = X7)
// ---------------------------------------------------------------------------
const st0Group = new THREE.Group();
st0Group.position.set(0, 0.16, 2.38);
machineGroup.add(st0Group);

const chute = new THREE.Mesh(new THREE.BoxGeometry(0.56, 0.10, 1.56), matDarkSteel);
chute.receiveShadow = true;
st0Group.add(chute);

const chuteRailLeft = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.16, 1.56), matAlum);
chuteRailLeft.position.set(-0.26, 0.11, 0);
st0Group.add(chuteRailLeft);

const chuteRailRight = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.16, 1.56), matAlum);
chuteRailRight.position.set(0.26, 0.11, 0);
st0Group.add(chuteRailRight);

const chuteEndStop = new THREE.Mesh(new THREE.BoxGeometry(0.56, 0.16, 0.05), matAlum);
chuteEndStop.position.set(0, 0.11, 0.76);
st0Group.add(chuteEndStop);

const p0LedMat = makeLedMaterial(0x1e293b);
const p0Led = new THREE.Mesh(new THREE.SphereGeometry(0.06, 16, 16), p0LedMat);
p0Led.position.set(-0.34, 0.14, -0.58);
st0Group.add(p0Led);

const s1LedMat = makeLedMaterial(0x1e293b);
const s1Probe = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 0.24, 16), matChrome);
s1Probe.position.set(0.34, 0.18, -0.58);
st0Group.add(s1Probe);
const s1Led = new THREE.Mesh(new THREE.SphereGeometry(0.055, 16, 16), s1LedMat);
s1Led.position.set(0.34, 0.32, -0.58);
st0Group.add(s1Led);

// ---------------------------------------------------------------------------
// Station 1 (+X): Posture Flip / Stamp Cylinder (Y0, a0=X1, a1=X0)
// ---------------------------------------------------------------------------
const stampBarrel = new THREE.Mesh(new THREE.CylinderGeometry(0.14, 0.14, 0.65, 20), matDarkSteel);
stampBarrel.position.set(nestRadius, 1.58, 0);
stampBarrel.castShadow = true;
machineGroup.add(stampBarrel);

const stampRodGroup = new THREE.Group();
stampRodGroup.position.set(nestRadius, 1.25, 0);
machineGroup.add(stampRodGroup);

const stampRod = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 0.65, 16), matChrome);
stampRod.position.y = -0.25;
stampRodGroup.add(stampRod);

const stampHead = new THREE.Mesh(new THREE.CylinderGeometry(0.18, 0.18, 0.12, 20), matOrangeAccent);
stampHead.position.y = -0.58;
stampHead.castShadow = true;
stampRodGroup.add(stampHead);

const a0LedMat = makeLedMaterial();
const a0Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), a0LedMat);
a0Led.position.set(nestRadius + 0.16, 1.82, 0.08);
machineGroup.add(a0Led);

const a1LedMat = makeLedMaterial();
const a1Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), a1LedMat);
a1Led.position.set(nestRadius + 0.16, 1.35, 0.08);
machineGroup.add(a1Led);

// ---------------------------------------------------------------------------
// Station 2 (-Z): Drill Cylinder (Y2/Y3, b0/b1), Drill Motor (Y7), Clamp Pusher (Y4/Y5, c0/c1)
// ---------------------------------------------------------------------------
const drillBarrel = new THREE.Mesh(new THREE.CylinderGeometry(0.15, 0.15, 0.65, 20), matDarkSteel);
drillBarrel.position.set(0, 1.72, -nestRadius);
drillBarrel.castShadow = true;
machineGroup.add(drillBarrel);

const drillHeadGroup = new THREE.Group();
drillHeadGroup.position.set(0, 1.38, -nestRadius);
machineGroup.add(drillHeadGroup);

const drillMotorBody = new THREE.Mesh(new THREE.CylinderGeometry(0.16, 0.16, 0.28, 20), matAlum);
drillMotorBody.position.y = -0.22;
drillMotorBody.castShadow = true;
drillHeadGroup.add(drillMotorBody);

const drillBit = new THREE.Mesh(new THREE.ConeGeometry(0.045, 0.36, 8), matChrome);
drillBit.rotation.x = Math.PI;
drillBit.position.y = -0.52;
drillHeadGroup.add(drillBit);

const drillMotorLedMat = makeLedMaterial();
const drillMotorLed = new THREE.Mesh(new THREE.TorusGeometry(0.17, 0.02, 10, 24), drillMotorLedMat);
drillMotorLed.rotation.x = Math.PI / 2;
drillMotorLed.position.y = -0.1;
drillHeadGroup.add(drillMotorLed);

const b0LedMat = makeLedMaterial();
const b0Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), b0LedMat);
b0Led.position.set(0.18, 1.94, -nestRadius);
machineGroup.add(b0Led);

const b1LedMat = makeLedMaterial();
const b1Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), b1LedMat);
b1Led.position.set(0.18, 1.48, -nestRadius);
machineGroup.add(b1Led);

// Black Diverter / Clamp Pusher (Cylinder C: Y4/Y5, c0/c1)
const clampMount = new THREE.Mesh(new THREE.BoxGeometry(0.36, 0.28, 0.52), matBlackPusher);
clampMount.position.set(0, 0.34, -2.02);
clampMount.castShadow = true;
machineGroup.add(clampMount);

const clampRodGroup = new THREE.Group();
clampRodGroup.position.set(0, 0.38, -1.76);
machineGroup.add(clampRodGroup);

const clampRod = new THREE.Mesh(new THREE.CylinderGeometry(0.04, 0.04, 0.48, 12), matChrome);
clampRod.rotation.x = Math.PI / 2;
clampRod.position.z = 0.12;
clampRodGroup.add(clampRod);

const clampJaw = new THREE.Mesh(new THREE.BoxGeometry(0.32, 0.18, 0.14), matBlackPusher);
clampJaw.position.z = 0.36;
clampJaw.castShadow = true;
clampRodGroup.add(clampJaw);

const c0LedMat = makeLedMaterial();
const c0Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), c0LedMat);
c0Led.position.set(-0.22, 0.5, -2.2);
machineGroup.add(c0Led);

const c1LedMat = makeLedMaterial();
const c1Led = new THREE.Mesh(new THREE.SphereGeometry(0.045, 12, 12), c1LedMat);
c1Led.position.set(-0.22, 0.5, -1.82);
machineGroup.add(c1Led);

// ---------------------------------------------------------------------------
// Station 3 (-X): Discharge Station (p1 = X11)
// ---------------------------------------------------------------------------
const st3Group = new THREE.Group();
st3Group.position.set(-1.92, 0.16, 0);
machineGroup.add(st3Group);

const exitRamp = new THREE.Mesh(new THREE.BoxGeometry(0.56, 0.12, 0.62), matDarkSteel);
st3Group.add(exitRamp);

const p1LedMat = makeLedMaterial();
const p1Led = new THREE.Mesh(new THREE.SphereGeometry(0.06, 16, 16), p1LedMat);
p1Led.position.set(-0.15, 0.14, 0.24);
st3Group.add(p1Led);

// ---------------------------------------------------------------------------
// Warning Tower Lamps (Y15=RL, Y16=YL, Y17=GL)
// ---------------------------------------------------------------------------
const towerGroup = new THREE.Group();
towerGroup.position.set(-2.55, 0.15, -2.05);
machineGroup.add(towerGroup);

const towerPole = new THREE.Mesh(new THREE.CylinderGeometry(0.045, 0.055, 1.35, 16), matChrome);
towerPole.position.y = 0.675;
towerGroup.add(towerPole);

const rlMat = makeLedMaterial(0x450a0a);
const ylMat = makeLedMaterial(0x422006);
const glMat = makeLedMaterial(0x052e16);

const rlMesh = new THREE.Mesh(new THREE.CylinderGeometry(0.11, 0.11, 0.22, 20), rlMat);
rlMesh.position.y = 1.78;
towerGroup.add(rlMesh);

const ylMesh = new THREE.Mesh(new THREE.CylinderGeometry(0.11, 0.11, 0.22, 20), ylMat);
ylMesh.position.y = 1.54;
towerGroup.add(ylMesh);

const glMesh = new THREE.Mesh(new THREE.CylinderGeometry(0.11, 0.11, 0.22, 20), glMat);
glMesh.position.y = 1.30;
towerGroup.add(glMesh);

const towerCap = new THREE.Mesh(new THREE.CylinderGeometry(0.115, 0.115, 0.05, 20), matDarkSteel);
towerCap.position.y = 1.91;
towerGroup.add(towerCap);

const towerLight = new THREE.PointLight(0xffffff, 0, 4.5);
towerLight.position.set(-2.55, 1.85, -2.05);
machineGroup.add(towerLight);

// ---------------------------------------------------------------------------
// Workpieces (strictly bound to PLC sensor / step / material state)
// ---------------------------------------------------------------------------
function createWorkpieceMesh() {
  const grp = new THREE.Group();
  const body = new THREE.Mesh(new THREE.BoxGeometry(0.36, 0.22, 0.36), matPlasticWorkpiece);
  body.castShadow = true;
  body.receiveShadow = true;
  grp.add(body);
  const groove = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.04, 0.37), matDarkSteel);
  groove.position.y = 0.1;
  grp.add(groove);
  grp.userData.body = body;
  grp.visible = false;
  machineGroup.add(grp);
  return grp;
}

const wpFeed = createWorkpieceMesh();     // Station 0 (p0)
const wpProcess = createWorkpieceMesh();  // Station 1 or 2 during cycle
const wpExit = createWorkpieceMesh();     // Station 3 (p1)

// Pre-allocated workpiece meshes inside the Station 0 feeding chute (入料槽, up to 6 slots)
const MAX_CHUTE_SLOTS = 6;
const chuteWorkpieceMeshes = Array.from({ length: MAX_CHUTE_SLOTS }, () => createWorkpieceMesh());

// ---------------------------------------------------------------------------
// Motion State (driven solely by PLC targets inside requestAnimationFrame)
// ---------------------------------------------------------------------------
const motion = {
  stampStroke: 0,
  drillStroke: 0,
  clampStroke: 0,
  turntableAngle: 0,
  drillBitAngle: 0,
  lastFrameTime: performance.now(),
};

function setLed(mat, isOn, onColorHex, intensity = 1.6) {
  if (isOn) {
    mat.color.setHex(onColorHex);
    mat.emissive.setHex(onColorHex);
    mat.emissiveIntensity = intensity;
  } else {
    mat.color.setHex(0x1e293b);
    mat.emissive.setHex(0x000000);
    mat.emissiveIntensity = 0;
  }
}

function applyMaterialAppearance(wpGroup, isMetal) {
  wpGroup.userData.body.material = isMetal ? matMetalWorkpiece : matPlasticWorkpiece;
}

function updateSceneFromPlc(dt) {
  const { x, y, material, step, isEmsTriggered } = plcState;

  // 1. Stamp Cylinder (Y0, a0=X1, a1=X0)
  let stampTarget = 0;
  if (x[0]) stampTarget = 1.0;
  else if (x[1]) stampTarget = 0.0;
  else if (y[0]) stampTarget = 0.7;
  motion.stampStroke += (stampTarget - motion.stampStroke) * Math.min(1, dt * 10);
  stampRodGroup.position.y = 1.25 - motion.stampStroke * 0.42;

  // 2. Drill Cylinder (Y2/Y3, b0=X3, b1=X2)
  let drillTarget = 0;
  if (x[2]) drillTarget = 1.0;
  else if (x[3]) drillTarget = 0.0;
  else if (y[2]) drillTarget = 0.7;
  else if (y[3]) drillTarget = 0.0;
  motion.drillStroke += (drillTarget - motion.drillStroke) * Math.min(1, dt * 10);
  drillHeadGroup.position.y = 1.38 - motion.drillStroke * 0.44;

  // 3. Clamp Pusher Cylinder (Y4/Y5, c0=X4, c1=X5)
  let clampTarget = 0;
  if (x[5]) clampTarget = 1.0;
  else if (x[4]) clampTarget = 0.0;
  else if (y[5]) clampTarget = 0.75;
  else if (y[4]) clampTarget = 0.0;
  motion.clampStroke += (clampTarget - motion.clampStroke) * Math.min(1, dt * 12);
  clampRodGroup.position.z = -1.76 + motion.clampStroke * 0.34;

  // 4. Turntable Motor (Y6) & Positioning Sensor (X6 s0)
  if (y[6] && !isEmsTriggered) {
    motion.turntableAngle += dt * 1.85;
  } else if (x[6]) {
    const stepAngle = Math.PI / 2;
    const nearest = Math.round(motion.turntableAngle / stepAngle) * stepAngle;
    motion.turntableAngle += (nearest - motion.turntableAngle) * Math.min(1, dt * 10);
  }
  turntablePivot.rotation.y = motion.turntableAngle;

  // 5. Drill Motor (Y7)
  if (y[7] && !isEmsTriggered) {
    motion.drillBitAngle += dt * 18;
    drillBit.rotation.y = motion.drillBitAngle;
  }

  // 6. Limit Switch & Sensor LEDs
  setLed(p0LedMat, x[8], 0x38bdf8);
  setLed(p1LedMat, x[9], 0x22c55e);
  setLed(s0RingMat, x[6], 0x22c55e, 1.2);
  setLed(s1LedMat, x[7], 0x38bdf8, 1.8);
  setLed(a0LedMat, x[1], 0x22c55e);
  setLed(a1LedMat, x[0], 0xf97316);
  setLed(b0LedMat, x[3], 0x22c55e);
  setLed(b1LedMat, x[2], 0xa855f7);
  setLed(c0LedMat, x[4], 0x22c55e);
  setLed(c1LedMat, x[5], 0xf59e0b);
  setLed(turntableMotorRingMat, y[6] && !isEmsTriggered, 0xf59e0b, 1.4);
  setLed(drillMotorLedMat, y[7] && !isEmsTriggered, 0x38bdf8, 1.6);

  // 7. Warning Tower Lamps (Y15=y[13], Y16=y[14], Y17=y[15])
  const rlOn = y[13];
  const ylOn = y[14];
  const glOn = y[15];
  setLed(rlMat, rlOn, 0xef4444, 2.0);
  setLed(ylMat, ylOn, 0xeab308, 2.0);
  setLed(glMat, glOn, 0x22c55e, 2.0);

  if (rlOn) {
    towerLight.color.setHex(0xef4444);
    towerLight.intensity = 1.4;
  } else if (ylOn) {
    towerLight.color.setHex(0xeab308);
    towerLight.intensity = 1.2;
  } else if (glOn) {
    towerLight.color.setHex(0x22c55e);
    towerLight.intensity = 1.1;
  } else {
    towerLight.intensity = 0;
  }

  // 8. Workpiece Visibility & Position strictly bound to PLC state
  const isMetal = material === 'Metal' || x[7];

  wpFeed.visible = x[8];
  if (wpFeed.visible) {
    wpFeed.position.set(0, 0.41, nestRadius);
    if (plcState.visionClass === 'Yellow' && !isMetal) {
      wpFeed.userData.body.material = matYellowWorkpiece;
    } else if (plcState.visionClass === 'Silver' || isMetal) {
      wpFeed.userData.body.material = matSilverWorkpiece;
    } else {
      applyMaterialAppearance(wpFeed, isMetal);
    }
  }

  // 8b. Feeding Chute (入料槽) Workpiece Queue
  const chuteItems = Array.isArray(plcState.chuteWorkpieces) ? plcState.chuteWorkpieces : [];
  for (let i = 0; i < chuteWorkpieceMeshes.length; i++) {
    const mesh = chuteWorkpieceMeshes[i];
    if (i < chuteItems.length) {
      mesh.visible = true;
      // Place queued workpieces from front (z=1.74) to back (z=2.98) inside the chute bed
      mesh.position.set(0, 0.32, 1.74 + i * 0.24);
      mesh.scale.set(0.92, 0.92, 0.58);
      mesh.userData.body.material = chuteItems[i] === 'Yellow' ? matYellowWorkpiece : matSilverWorkpiece;
    } else {
      mesh.visible = false;
    }
  }

  wpExit.visible = x[9];
  if (wpExit.visible) {
    wpExit.position.set(-nestRadius, 0.41, 0);
    applyMaterialAppearance(wpExit, material === 'Metal');
  }

  const atStation2 = y[2] || x[2] || y[5] || x[5] || y[7] || step === 4 || step === 5;
  const atStation1 = y[0] || x[0] || step === 2 || step === 3;
  wpProcess.visible = !x[8] && !x[9] && (atStation1 || atStation2 || material !== 'None');
  if (wpProcess.visible) {
    if (atStation2) {
      wpProcess.position.set(0, 0.41, -nestRadius);
    } else {
      wpProcess.position.set(nestRadius, 0.41, 0);
    }
    applyMaterialAppearance(wpProcess, isMetal);
  }
}

// ---------------------------------------------------------------------------
// HUD Binding
// ---------------------------------------------------------------------------
function updateHud() {
  const { x, y, step, stepPhase, mode, material, counts, isEmsTriggered, isAtHome, connected, visionClass, visionConfidence, chuteWorkpieces } = plcState;

  dom.wsBadge.textContent = connected ? '已連線' : '離線';
  dom.wsBadge.className = `badge ${connected ? 'badge-online' : 'badge-offline'}`;

  if (dom.hudVision) {
    const pct = Math.round((visionConfidence || 0) * 100);
    dom.hudVision.textContent = visionClass === 'NULL' ? 'NULL' : `${visionClass} (${pct}%)`;
    dom.hudVision.className = 'kv-value';
    if (visionClass === 'Yellow') dom.hudVision.classList.add('vision-tag-yellow');
    else if (visionClass === 'Silver') dom.hudVision.classList.add('vision-tag-silver');
  }
  if (dom.hudChuteCount) {
    dom.hudChuteCount.textContent = `${Array.isArray(chuteWorkpieces) ? chuteWorkpieces.length : 0} 件`;
  }

  dom.emsBanner.classList.toggle('hidden', !isEmsTriggered);
  dom.emsLockTag.classList.toggle('hidden', !isEmsTriggered);

  dom.hudMode.textContent = mode || '--';
  dom.hudHome.textContent = isAtHome ? '已回原點' : '非原點';
  dom.hudStep.textContent = `Step ${step} — ${stepPhase}`;

  dom.hudMaterial.textContent = material || 'None';
  dom.hudMaterial.className = 'kv-value material-tag';
  if (material === 'Plastic') dom.hudMaterial.classList.add('mat-plastic');
  else if (material === 'Metal') dom.hudMaterial.classList.add('mat-metal');

  dom.countPlastic.textContent = String(counts.plastic ?? 0);
  dom.countMetal.textContent = String(counts.metal ?? 0);
  dom.countTotal.textContent = String(counts.total ?? 0);

  dom.lampRl.classList.toggle('on-rl', Boolean(y[13]));
  dom.lampYl.classList.toggle('on-yl', Boolean(y[14]));
  dom.lampGl.classList.toggle('on-gl', Boolean(y[15]));

  dom.senP0.classList.toggle('active', Boolean(x[8]));
  dom.senP1.classList.toggle('active', Boolean(x[9]));
  dom.senS0.classList.toggle('active', Boolean(x[6]));
  dom.senS1.classList.toggle('active', Boolean(x[7]));
  dom.senA0.classList.toggle('active', Boolean(x[1]));
  dom.senA1.classList.toggle('active', Boolean(x[0]));
  dom.senB0.classList.toggle('active', Boolean(x[3]));
  dom.senB1.classList.toggle('active', Boolean(x[2]));
  dom.senC0.classList.toggle('active', Boolean(x[4]));
  dom.senC1.classList.toggle('active', Boolean(x[5]));

  for (const btn of dom.yButtons) {
    const idx = Number(btn.dataset.y);
    const isOn = Boolean(y[idx]);
    btn.classList.toggle('on', isOn);
    btn.disabled = isEmsTriggered || !connected;
  }
}

// ---------------------------------------------------------------------------
// WebSocket Client (ws://${location.host}/ws -> fallback ws://localhost:18765/ws)
// ---------------------------------------------------------------------------
let ws = null;

function getPrimaryWsUrl() {
  const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
  return location.host ? `${proto}//${location.host}/ws` : 'ws://localhost:18765/ws';
}

function connectWebSocket(url = getPrimaryWsUrl()) {
  if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) {
    ws.close();
  }

  const socket = new WebSocket(url);
  ws = socket;

  socket.addEventListener('open', () => {
    plcState.connected = true;
    dom.forceFeedback.textContent = `已連線至 ${url}`;
    dom.forceFeedback.className = 'force-feedback ok';
    updateHud();
  });

  socket.addEventListener('close', () => {
    if (ws === socket) {
      plcState.connected = false;
      updateHud();
    }
  });

  socket.addEventListener('error', () => {
    if (url !== 'ws://localhost:18765/ws') {
      connectWebSocket('ws://localhost:18765/ws');
      return;
    }
    plcState.connected = false;
    dom.forceFeedback.textContent = 'WebSocket 連線失敗，請確認 C# 伺服器已啟動';
    dom.forceFeedback.className = 'force-feedback err';
    updateHud();
  });

  socket.addEventListener('message', (event) => {
    let msg;
    try {
      msg = JSON.parse(event.data);
    } catch {
      return;
    }

    if (msg.type === 'state') {
      if (Array.isArray(msg.x) && msg.x.length >= 16) plcState.x = msg.x;
      if (Array.isArray(msg.y) && msg.y.length >= 16) plcState.y = msg.y;
      plcState.step = msg.step ?? 0;
      plcState.stepPhase = msg.stepPhase ?? '';
      plcState.mode = msg.mode ?? '--';
      plcState.material = msg.material ?? 'None';
      plcState.counts = msg.counts ?? { plastic: 0, metal: 0, total: 0 };
      plcState.isEmsTriggered = Boolean(msg.isEmsTriggered);
      plcState.isAtHome = Boolean(msg.isAtHome);
      plcState.visionClass = msg.visionClass ?? 'NULL';
      plcState.visionConfidence = msg.visionConfidence ?? 0;
      plcState.chuteWorkpieces = Array.isArray(msg.chuteWorkpieces) ? msg.chuteWorkpieces : [];
      plcState.timestampMs = msg.timestampMs ?? 0;
      updateHud();
    } else if (msg.type === 'forceYResult') {
      const label = `Y${msg.index} -> ${msg.on ? 'ON' : 'OFF'}`;
      if (msg.accepted) {
        dom.forceFeedback.textContent = `指令成功: ${label}`;
        dom.forceFeedback.className = 'force-feedback ok';
      } else {
        dom.forceFeedback.textContent = `指令拒絕 (${label}): ${msg.reason || '未知原因'}`;
        dom.forceFeedback.className = 'force-feedback err';
      }
    }
  });
}

// Button handlers
dom.btnReconnect.addEventListener('click', () => connectWebSocket());

for (const btn of dom.yButtons) {
  btn.addEventListener('click', () => {
    if (plcState.isEmsTriggered || !ws || ws.readyState !== WebSocket.OPEN) return;
    const index = Number(btn.dataset.y);
    const nextOn = !Boolean(plcState.y[index]);
    ws.send(JSON.stringify({ type: 'forceY', index, on: nextOn }));
  });
}

dom.camIso.addEventListener('click', () => {
  camera.position.set(5.4, 4.8, 5.8);
  controls.target.set(0, 0.55, 0);
  controls.update();
});

function sendChuteAction(action, material = null) {
  if (!ws || ws.readyState !== WebSocket.OPEN) return;
  ws.send(JSON.stringify({ type: 'chuteAction', action, material }));
}

dom.btnChuteYellow?.addEventListener('click', () => sendChuteAction('add', 'Yellow'));
dom.btnChuteSilver?.addEventListener('click', () => sendChuteAction('add', 'Silver'));
dom.btnChuteClear?.addEventListener('click', () => sendChuteAction('clear'));

dom.camTop.addEventListener('click', () => {
  camera.position.set(0, 7.6, 0.01);
  controls.target.set(0, 0.3, 0);
  controls.update();
});

dom.camFront.addEventListener('click', () => {
  camera.position.set(0, 2.2, 6.8);
  controls.target.set(0, 0.7, 0);
  controls.update();
});

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(window.innerWidth, window.innerHeight);
});

// ---------------------------------------------------------------------------
// Render Loop
// ---------------------------------------------------------------------------
function animate(now) {
  const dt = Math.min(0.05, Math.max(0.001, (now - motion.lastFrameTime) / 1000));
  motion.lastFrameTime = now;

  updateSceneFromPlc(dt);
  controls.update();
  renderer.render(scene, camera);
  requestAnimationFrame(animate);
}

updateHud();
connectWebSocket();
requestAnimationFrame(animate);
