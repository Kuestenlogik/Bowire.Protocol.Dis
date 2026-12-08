// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0
//
// Thin MapLibre layer. It knows markers, not entities: it reports clicks
// and moves to Blazor and draws what Blazor tells it to.

// Force colours come from app.css, so they follow the light and dark theme.
const forceColour = force => `var(--force-${[1, 2, 3].includes(force) ? force : 0})`;

let map = null;
let dotnet = null;
let basemaps = [];
let initialBasemap = {};
let currentBasemap = null;
let followIntervalMs = 100;
let following = null;
let lastFollowSend = 0;
let followPending = null;
let followTimer = null;
const markers = new Map();

// Objects of other simulations, by "site:application:number": where the last
// update put them, their velocity east and north in m/s, and when it came.
const remotes = new Map();
let animation = null;
const metresPerDegree = 6371008.8 * Math.PI / 180;

function styleFor(basemap) {
  if (basemap.kind === 'style') return basemap.url;
  if (basemap.kind === 'raster') {
    return {
      version: 8,
      sources: { base: { type: 'raster', tiles: basemap.tiles, tileSize: 256, attribution: basemap.attribution ?? '' } },
      layers: [{ id: 'base', type: 'raster', source: 'base' }],
    };
  }
  return { version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': basemap.color } }] };
}

function sendFollowMove() {
  followTimer = null;
  if (following === null || followPending === null) return;
  lastFollowSend = performance.now();
  dotnet.invokeMethodAsync('OnMarkerMoved', following, followPending.lat, followPending.lng, true);
  followPending = null;
}

function endFollow(report) {
  if (following === null) return;
  clearTimeout(followTimer);
  followTimer = null;
  followPending = null;
  const id = following;
  const marker = markers.get(id);
  following = null;
  map.getCanvas().style.cursor = '';
  if (!marker) return;
  marker.getElement().style.pointerEvents = '';
  marker.setDraggable(true);
  if (report) {
    const p = marker.getLngLat();
    dotnet.invokeMethodAsync('OnFollowEnded', id, p.lat, p.lng);
  }
}

function onKeyDown(e) {
  if (e.key === 'Escape') endFollow(true);
}

export function init(element, dotnetRef, options) {
  dotnet = dotnetRef;
  basemaps = options.basemaps;
  followIntervalMs = 1000 / options.followMaxUpdatesPerSecond;
  // The basemap to start with follows the page's theme (theme.js).
  initialBasemap = options.initialBasemap ?? {};
  const initial = basemaps.find(b => b.id === initialBasemap[theme()]) ?? basemaps[0];
  currentBasemap = initial.id;
  map = new maplibregl.Map({
    container: element,
    style: styleFor(initial),
    center: [options.longitude, options.latitude],
    zoom: options.zoom,
  });
  map.addControl(new maplibregl.NavigationControl(), 'top-left');

  map.on('click', e => {
    if (following !== null) {
      markers.get(following)?.setLngLat(e.lngLat);
      endFollow(true);
      return;
    }
    dotnet.invokeMethodAsync('OnMapClick', e.lngLat.lat, e.lngLat.lng);
  });

  map.on('mousemove', e => {
    if (following === null) return;
    markers.get(following)?.setLngLat(e.lngLat);
    followPending = e.lngLat;
    // Throttled, but the last position of a burst is sent late rather than
    // dropped: where the mouse stops is where the object has to end up.
    const wait = followIntervalMs - (performance.now() - lastFollowSend);
    if (wait <= 0) sendFollowMove();
    else if (followTimer === null) followTimer = setTimeout(sendFollowMove, wait);
  });

  window.addEventListener('keydown', onKeyDown);
  window.addEventListener('sandbox-theme', onThemeChanged);
  return initial.id;
}

function theme() {
  return document.documentElement.dataset.theme === 'light' ? 'light' : 'dark';
}

// A theme switch takes the basemap along, unless one was picked by hand.
function onThemeChanged() {
  const other = theme() === 'light' ? initialBasemap.dark : initialBasemap.light;
  const next = initialBasemap[theme()];
  if (!next || currentBasemap !== other) return;
  setBasemap(next);
  dotnet.invokeMethodAsync('OnBasemapChanged', next);
}

export function setBasemap(id) {
  const basemap = basemaps.find(b => b.id === id);
  // Markers are DOM elements on top of the map and survive a style change.
  if (!basemap) return;
  currentBasemap = id;
  map.setStyle(styleFor(basemap));
}

export function upsertMarker(m) {
  let marker = markers.get(m.id);
  if (!marker) {
    const el = document.createElement('div');
    el.className = 'entity-marker';
    el.innerHTML = '<span class="dot"></span><span class="label"></span>';
    el.addEventListener('click', ev => {
      ev.stopPropagation();
      dotnet.invokeMethodAsync('OnMarkerSelected', m.id);
    });
    marker = new maplibregl.Marker({ element: el, draggable: true, anchor: 'left' })
      .setLngLat([m.longitude, m.latitude])
      .addTo(map);
    marker.on('dragend', () => {
      const p = marker.getLngLat();
      dotnet.invokeMethodAsync('OnMarkerMoved', m.id, p.lat, p.lng, false);
    });
    markers.set(m.id, marker);
  }
  const el = marker.getElement();
  el.querySelector('.dot').style.background = forceColour(m.force);
  el.querySelector('.label').textContent = m.name;
  el.classList.toggle('selected', m.selected);
  // While following, the mouse owns the position; Blazor's echo lags behind it.
  if (following !== m.id) marker.setLngLat([m.longitude, m.latitude]);
}

export function upsertRemote(r) {
  let remote = remotes.get(r.id);
  if (!remote) {
    const el = document.createElement('div');
    el.className = 'entity-marker remote';
    el.innerHTML = '<span class="dot"></span><span class="label"></span>';
    el.addEventListener('click', ev => {
      ev.stopPropagation();
      dotnet.invokeMethodAsync('OnRemoteSelected', r.id);
    });
    // Read-only: not draggable, and no follow.
    // A marker needs its position before it goes on the map.
    remote = {
      marker: new maplibregl.Marker({ element: el, draggable: false, anchor: 'left' })
        .setLngLat([r.longitude, r.latitude])
        .addTo(map),
    };
    remotes.set(r.id, remote);
  }
  const el = remote.marker.getElement();
  el.querySelector('.dot').style.borderColor = forceColour(r.force);
  el.querySelector('.label').textContent = r.name;
  el.classList.toggle('selected', r.selected);
  Object.assign(remote, { lat: r.latitude, lng: r.longitude, east: r.east, north: r.north, at: performance.now() });
  remote.marker.setLngLat([r.longitude, r.latitude]);
  if ((r.east || r.north) && animation === null) animation = requestAnimationFrame(extrapolate);
}

// Dead reckoning FPW between two updates: position plus velocity times the
// time since. On the scale of a few seconds the tangent plane is enough.
function extrapolate(now) {
  animation = null;
  let moving = false;
  for (const remote of remotes.values()) {
    if (!remote.east && !remote.north) continue;
    moving = true;
    const seconds = (now - remote.at) / 1000;
    const lat = remote.lat + (remote.north * seconds) / metresPerDegree;
    const lng = remote.lng + (remote.east * seconds) / (metresPerDegree * Math.cos(remote.lat * Math.PI / 180));
    remote.marker.setLngLat([lng, lat]);
  }
  if (moving) animation = requestAnimationFrame(extrapolate);
}

export function removeRemote(id) {
  remotes.get(id)?.marker.remove();
  remotes.delete(id);
}

export function removeMarker(id) {
  if (following === id) endFollow(false);
  markers.get(id)?.remove();
  markers.delete(id);
}

export function startFollow(id) {
  endFollow(true);
  const marker = markers.get(id);
  if (!marker) return;
  following = id;
  lastFollowSend = 0;
  marker.setDraggable(false);
  // Let clicks and moves through to the map: the marker sits under the cursor.
  marker.getElement().style.pointerEvents = 'none';
  map.getCanvas().style.cursor = 'crosshair';
}

export function stopFollow() {
  endFollow(false);
}

export function dispose() {
  window.removeEventListener('keydown', onKeyDown);
  window.removeEventListener('sandbox-theme', onThemeChanged);
  following = null;
  markers.clear();
  if (animation !== null) cancelAnimationFrame(animation);
  animation = null;
  remotes.clear();
  map?.remove();
  map = null;
}
