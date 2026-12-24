import { For, createSignal, onCleanup, onMount, type JSX } from 'solid-js';

// The Christmas mode shows itself from December 1 to January 6, on this computer's clock.
export function isChristmasSeason(date = new Date()): boolean {
  return date.getMonth() === 11 || (date.getMonth() === 0 && date.getDate() <= 6);
}

const OFF_KEY = 'gm.christmas';
const reducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)');

/** `season`: the toggle is offered. `on`: the decorations are drawn. Both start false, so the prerendered page never carries them. */
export function createChristmas() {
  const [season, setSeason] = createSignal(false);
  const [enabled, setEnabled] = createSignal(true);
  onMount(() => { setEnabled(localStorage.getItem(OFF_KEY) !== 'off'); setSeason(isChristmasSeason()); });
  const toggle = () => {
    const next = !enabled();
    setEnabled(next);
    if (next) localStorage.removeItem(OFF_KEY); else localStorage.setItem(OFF_KEY, 'off');
  };
  return { season, on: () => season() && enabled(), toggle };
}

type Flake = { x: number; y: number; layer: number; size: number; speed: number; phase: number; push: number };
// Far to near: smaller and slower, then bigger, faster and blurrier.
const LAYERS = [
  { count: 120, size: [1, 1.8], speed: [14, 24], alpha: .4, soft: .5 },
  { count: 70, size: [2, 3.2], speed: [28, 44], alpha: .6, soft: .35 },
  { count: 24, size: [5, 8], speed: [55, 80], alpha: .3, soft: .05 },
];
const between = (range: number[]) => range[0] + Math.random() * (range[1] - range[0]);

function flakeSprite(soft: number): HTMLCanvasElement {
  const sprite = document.createElement('canvas');
  sprite.width = sprite.height = 32;
  const pen = sprite.getContext('2d')!;
  const fill = pen.createRadialGradient(16, 16, 16 * soft, 16, 16, 16);
  fill.addColorStop(0, '#ffffff');
  fill.addColorStop(1, '#dcebff00');
  pen.fillStyle = fill;
  pen.fillRect(0, 0, 32, 32);
  return sprite;
}

export function Snow() {
  let canvas!: HTMLCanvasElement;
  onMount(() => {
    const pen = canvas.getContext('2d')!;
    const motion = reducedMotion();
    const sprites = LAYERS.map((layer) => flakeSprite(layer.soft));
    let width = 0, height = 0, frame = 0, last = 0, clock = 0;
    let mouseX = -9999, mouseY = -9999;
    let flakes: Flake[] = [];

    const draw = () => {
      pen.clearRect(0, 0, width, height);
      for (const flake of flakes) {
        pen.globalAlpha = LAYERS[flake.layer].alpha;
        const side = flake.size * 2;
        pen.drawImage(sprites[flake.layer], flake.x - flake.size, flake.y - flake.size, side, side);
      }
    };
    const step = (now: number) => {
      const dt = Math.min((now - last) / 1000, .05);
      last = now; clock += dt;
      const wind = Math.sin(clock * .13) * 16 + Math.sin(clock * .37) * 7;
      for (const flake of flakes) {
        const depth = (flake.layer + 1) / LAYERS.length;
        const dx = flake.x - mouseX, dy = flake.y - mouseY;
        const distance = Math.hypot(dx, dy);
        if (distance < 90) flake.push += (dx >= 0 ? 1 : -1) * (90 - distance) * 5 * dt;
        flake.push *= Math.exp(-2 * dt);
        flake.x += (wind * depth + Math.sin(clock + flake.phase) * 9 + flake.push) * dt;
        flake.y += flake.speed * dt;
        if (flake.y > height + 10) { flake.y = -10; flake.x = Math.random() * width; flake.push = 0; }
        if (flake.x > width + 10) flake.x = -10; else if (flake.x < -10) flake.x = width + 10;
      }
      draw();
      frame = requestAnimationFrame(step);
    };
    // Nothing runs while the window is hidden; without animations the snow is a still picture.
    const restart = () => {
      cancelAnimationFrame(frame);
      if (document.hidden) return;
      if (motion.matches) { draw(); return; }
      last = performance.now();
      frame = requestAnimationFrame(step);
    };
    const resize = () => {
      const oldWidth = width, oldHeight = height;
      width = canvas.clientWidth; height = canvas.clientHeight;
      if (!width || !height) return;
      const ratio = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = width * ratio; canvas.height = height * ratio;
      pen.setTransform(ratio, 0, 0, ratio, 0, 0);
      if (flakes.length) for (const flake of flakes) { flake.x *= width / oldWidth; flake.y *= height / oldHeight; }
      else flakes = LAYERS.flatMap((layer, index) => Array.from({ length: layer.count }, () => ({
        x: Math.random() * width, y: Math.random() * height, layer: index,
        size: between(layer.size), speed: between(layer.speed), phase: Math.random() * Math.PI * 2, push: 0,
      })));
      draw();
    };
    const onMouse = (event: MouseEvent) => {
      const box = canvas.getBoundingClientRect();
      mouseX = event.clientX - box.left; mouseY = event.clientY - box.top;
    };
    const observer = new ResizeObserver(resize);
    observer.observe(canvas);
    resize(); restart();
    document.addEventListener('visibilitychange', restart);
    window.addEventListener('mousemove', onMouse, { passive: true });
    motion.addEventListener('change', restart);
    onCleanup(() => {
      cancelAnimationFrame(frame); observer.disconnect();
      document.removeEventListener('visibilitychange', restart);
      window.removeEventListener('mousemove', onMouse);
      motion.removeEventListener('change', restart);
    });
  });
  return <canvas ref={canvas} class="xmas-snow" aria-hidden="true"/>;
}

/** Snow that piles up on the lower edge of the top bar. */
export const SnowDrift = () => (
  <svg class="xmas-drift" viewBox="0 0 1200 12" preserveAspectRatio="none" aria-hidden="true">
    <path d="M0 12V7C60 3 120 4 190 7S330 9 400 5 540 2 620 6 760 9 840 5 980 3 1050 7 1150 8 1200 4V12Z"/>
  </svg>
);

const BULBS = ['#ff9a55', '#ffd36b', '#ff5f52', '#54d68a'];
export const Lights = () => (
  <div class="xmas-lights" aria-hidden="true">
    <For each={Array.from({ length: 14 }, (_, index) => index)}>{(index) => (
      <span class="xmas-wire"><i style={{ '--bulb': BULBS[index % 4], 'animation-delay': `${(index % 4) * -.9}s` } as JSX.CSSProperties}/></span>
    )}</For>
  </div>
);

export const SantaHat = () => (
  <svg class="xmas-hat" viewBox="0 0 48 34" aria-hidden="true">
    <path fill="#d8382f" d="M7 25C9 10 21 1 33 4c6 2 9 7 10 13-4-4-8-5-11-3 3 3 5 7 6 11Z"/>
    <path fill="#a92720" d="M32 14c-3-3-7-4-11-3 5 2 9 7 11 14h6c-1-4-3-8-6-11Z"/>
    <rect x="3" y="23" width="38" height="8" rx="4" fill="#fbf8f1"/>
    <circle cx="43" cy="18" r="4.5" fill="#fbf8f1"/>
  </svg>
);

let lastClick = { x: -1, y: -1 };
if (typeof window !== 'undefined') window.addEventListener('pointerdown', (event) => { lastClick = { x: event.clientX, y: event.clientY }; }, { passive: true });
let burstRunning = false;

/** Golden sparks and flakes from the last click; one at a time. */
export function celebrate() {
  if (burstRunning || document.hidden || reducedMotion().matches) return;
  burstRunning = true;
  const canvas = document.createElement('canvas');
  canvas.className = 'xmas-burst';
  canvas.width = window.innerWidth; canvas.height = window.innerHeight;
  document.body.append(canvas);
  const pen = canvas.getContext('2d')!;
  const x = lastClick.x < 0 ? canvas.width / 2 : lastClick.x, y = lastClick.y < 0 ? canvas.height / 2 : lastClick.y;
  const colors = ['#ffd36b', '#ffb347', '#ffffff', '#dcebff'];
  const parts = Array.from({ length: 60 }, (_, index) => {
    const angle = Math.random() * Math.PI * 2, power = 90 + Math.random() * 260;
    return { x, y, vx: Math.cos(angle) * power, vy: Math.sin(angle) * power - 140, size: 5 + Math.random() * 7, spin: Math.random() * 3, color: colors[index % 4], star: index % 4 < 2 };
  });
  const start = performance.now();
  let last = start;
  const step = (now: number) => {
    const age = (now - start) / 1600, dt = Math.min((now - last) / 1000, .05);
    last = now;
    if (age >= 1) { canvas.remove(); burstRunning = false; return; }
    pen.clearRect(0, 0, canvas.width, canvas.height);
    pen.globalAlpha = 1 - Math.max(age, 0) ** 2;
    for (const part of parts) {
      part.vy += 260 * dt; part.vx *= 1 - 1.2 * dt;
      part.x += part.vx * dt; part.y += part.vy * dt; part.spin += 2 * dt;
      pen.save(); pen.translate(part.x, part.y); pen.rotate(part.spin); pen.beginPath();
      if (part.star) {
        for (let k = 0; k < 8; k++) { const r = k % 2 ? part.size * .28 : part.size; pen.lineTo(Math.cos(k * Math.PI / 4) * r, Math.sin(k * Math.PI / 4) * r); }
        pen.closePath(); pen.fillStyle = part.color; pen.fill();
      } else {
        for (let k = 0; k < 3; k++) { const cx = Math.cos(k * Math.PI / 3) * part.size * .8, cy = Math.sin(k * Math.PI / 3) * part.size * .8; pen.moveTo(-cx, -cy); pen.lineTo(cx, cy); }
        pen.lineWidth = 1.5; pen.strokeStyle = part.color; pen.stroke();
      }
      pen.restore();
    }
    requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}
