// What the game asks of the page: storage, sound, and words for screen readers.

// ---- Storage: every saved file is one IndexedDB record, named by its path. ----

const store = new Promise((resolve) => {
  try {
    const open = indexedDB.open('quest', 1);
    open.onupgradeneeded = () => open.result.createObjectStore('files');
    open.onsuccess = () => resolve(open.result);
    open.onerror = () => resolve(null);
  } catch {
    resolve(null); // Private windows may refuse storage; the game still plays.
  }
});

async function request(mode, action) {
  const db = await store;
  if (!db) return undefined;
  return new Promise((resolve) => {
    const asked = action(db.transaction('files', mode).objectStore('files'));
    asked.onsuccess = () => resolve(asked.result);
    asked.onerror = () => { console.warn('Quest storage:', asked.error); resolve(undefined); };
  });
}

export async function fileNames() {
  return ((await request('readonly', (files) => files.getAllKeys())) ?? []).join('\n');
}

export async function readFile(name) {
  return base64((await request('readonly', (files) => files.get(name))) ?? new Uint8Array());
}

function base64(bytes) {
  let text = '';
  for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(text);
}

export function writeFile(name, content) {
  // The array belongs to the runtime's memory, so keep a copy.
  const copy = new Uint8Array(content);
  request('readwrite', (files) => files.put(copy, name));
}

export function deleteFile(name) {
  request('readwrite', (files) => files.delete(name));
}

// ---- Saved games in and out, as a download and an upload. ----

export function download(name, content) {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([new Uint8Array(content)], { type: 'application/octet-stream' }));
  link.download = name;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 60000);
}

export function choose() {
  return new Promise((resolve) => {
    const input = document.createElement('input');
    input.type = 'file';
    input.oncancel = () => resolve(null);
    input.onchange = async () => resolve(input.files.length ? base64(new Uint8Array(await input.files[0].arrayBuffer())) : null);
    input.click();
  });
}

// ---- Sound ----

let audio = null;
let playUntil = 0;

function allowSound() {
  audio ??= new AudioContext();
  if (audio.state === 'suspended') audio.resume();
}

for (const gesture of ['pointerdown', 'keydown']) {
  window.addEventListener(gesture, allowSound, { capture: true, passive: true });
}

export function queuedSound() {
  if (!audio || audio.state !== 'running' || document.hidden) return -1;
  return Math.max(0, playUntil - audio.currentTime);
}

export function queueSound(bytes, rate) {
  const copy = new Uint8Array(bytes);
  const samples = new Int16Array(copy.buffer);
  const buffer = audio.createBuffer(1, samples.length, rate);
  const channel = buffer.getChannelData(0);
  for (let i = 0; i < samples.length; i++) channel[i] = samples[i] / 32768;
  const source = audio.createBufferSource();
  source.buffer = buffer;
  source.connect(audio.destination);
  playUntil = Math.max(playUntil, audio.currentTime + 0.05);
  source.start(playUntil);
  playUntil += buffer.duration;
}

// ---- The page ----

export function reducesMotion() {
  return matchMedia('(prefers-reduced-motion: reduce)').matches;
}

export function announce(text) {
  document.getElementById('spoken').textContent = text;
}

export function ready() {
  document.getElementById('splash')?.remove();
}

export function ended() {
  document.getElementById('ended').showModal();
}
