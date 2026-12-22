import { views, features, openTripForm, openProfile } from './ui.js';

const app = document.querySelector('#app');
const dialog = document.querySelector('#dialog');
const toastBox = document.querySelector('#toast');
const identityKey = 'travelmate.identity';
const signedOutKey = 'travelmate.signed-out';
const storage = {
  read(key) { try { return JSON.parse(localStorage.getItem(key)); } catch { return null; } },
  set(key, value) { try { localStorage.setItem(key, JSON.stringify(value)); } catch { /* Storage can be unavailable. */ } },
  remove(key) { try { localStorage.removeItem(key); } catch { /* Storage can be unavailable. */ } }
};
const invitation = new URLSearchParams(location.hash.slice(1)).get('invite');
if (invitation) history.replaceState(null, '', location.pathname);
export const state = {
  user: null, offline: false, page: 1, filter: '', view: 'trips', tripId: null,
  trip: null, tab: 'itinerary', suggestions: [], places: [], notificationCount: 0,
  invitation, checklistGroup: '', checklistStatus: '', auditPage: 1
};
let accessToken;
let refreshing;
let version = 0;
let toastTimer;
let authMode = 'login';
let busy = false;

export const $ = (selector, root = document) => root.querySelector(selector);
export const escape = (value = '') => String(value ?? '').replace(/[&<>"']/g, char =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
export const e = escape;
export const val = (form, name) => new FormData(form).get(name);
export const hhmm = value => value ? value.slice(0, 5) : '';
export const displayDate = value => value ? new Intl.DateTimeFormat('vi-VN', { dateStyle: 'medium', timeZone: 'UTC' })
  .format(new Date(`${value.slice(0, 10)}T00:00:00Z`)) : '';
export const timestamp = value => new Intl.DateTimeFormat('vi-VN', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(value));
export const dayString = date => date.toISOString().slice(0, 10);
export const today = () => {
  const now = new Date();
  return dayString(new Date(now.getTime() - now.getTimezoneOffset() * 60000));
};
export const tripPath = (suffix = '') => `/api/trips/${state.tripId}${suffix}`;
export const canEdit = () => !state.offline && ['Owner', 'Editor'].includes(state.trip?.role);
export const isOwner = () => !state.offline && state.trip?.role === 'Owner';

export function toast(message) {
  toastBox.className = 'toast';
  toastBox.textContent = message;
  toastBox.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { toastBox.hidden = true; }, 3800);
}

function cacheKey(id) { return `travelmate.itinerary.${id}`; }
function remember(user) {
  const previous = storage.read(identityKey);
  if (previous && previous.id !== user.id) storage.remove(cacheKey(previous.id));
  state.user = user;
  const { id, email, name } = user;
  storage.set(identityKey, { id, email, name });
}
function forget() {
  const identity = storage.read(identityKey);
  if (identity) storage.remove(cacheKey(identity.id));
  storage.remove(identityKey);
  accessToken = null;
  state.user = null;
  state.trip = null;
  state.tripId = null;
  state.view = 'trips';
  state.tab = 'itinerary';
  state.suggestions = [];
  state.places = [];
  state.invitation = null;
  state.notificationCount = 0;
}

function cachePath(path) { return /^\/api\/trips(?:\?|\/[0-9a-f-]{36}$)/i.test(path); }
function safeTrip(trip) {
  const { id, name, destination, description, startDate, endDate, timeZone, role, status, activities, conflicts } = trip;
  return { id, name, destination, description, startDate, endDate, timeZone, role, status, activities, conflicts };
}
function cacheRead(path) {
  if (!state.user || !cachePath(path)) return undefined;
  const cache = storage.read(cacheKey(state.user.id)) ?? {};
  if (cache[path] !== undefined) return cache[path];
  if (!path.startsWith('/api/trips?')) return undefined;
  const cacheTrips = Object.entries(cache).filter(([key]) => /^\/api\/trips\/[0-9a-f-]{36}$/i.test(key))
    .map(([, trip]) => ({ ...trip, activityCount: trip.activities.length }));
  const filter = new URL(path, location.origin).searchParams.get('status');
  const items = cacheTrips.filter(trip => !filter || trip.status === filter);
  return { items, total: items.length, page: 1, pageSize: Math.max(items.length, 1) };
}
function cacheSave(path, value) {
  if (!state.user || !cachePath(path)) return;
  const key = cacheKey(state.user.id);
  const cache = storage.read(key) ?? {};
  delete cache[path];
  if (value !== undefined) cache[path] = path.includes('?') ? value : safeTrip(value);
  const entries = Object.entries(cache);
  storage.set(key, Object.fromEntries(entries.slice(-35)));
}
function removeTripCache(id) {
  if (!state.user || !id) return;
  const key = cacheKey(state.user.id);
  const cache = storage.read(key) ?? {};
  delete cache[`/api/trips/${id}`];
  for (const query of Object.keys(cache).filter(path => path.includes('?'))) {
    const page = cache[query];
    const items = page.items.filter(item => item.id !== id);
    cache[query] = { ...page, items, total: Math.max(0, page.total - (page.items.length - items.length)) };
  }
  storage.set(key, cache);
}

class RequestError extends Error {
  constructor(message, status = 0) { super(message); this.status = status; }
}
async function checked(response) {
  if (response.ok) return response;
  const problem = await response.json().catch(() => null);
  const labels = { 400: 'Dữ liệu không hợp lệ.', 401: 'Vui lòng đăng nhập lại.', 403: 'Bạn không có quyền.',
    404: 'Không tìm thấy dữ liệu.', 413: 'Tệp quá lớn.', 429: 'Hãy thử lại sau một phút.' };
  throw new RequestError(problem?.title || labels[response.status] || 'Máy chủ đang gặp lỗi.', response.status);
}
async function network(path, options) {
  try { return await fetch(path, { cache: 'no-store', ...options }); }
  catch { throw new RequestError('Mất kết nối với máy chủ.'); }
}
function authPost(action, data) {
  return network(`/api/auth/${action}`, { method: 'POST',
    headers: { 'Content-Type': 'application/json', ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}) },
    body: JSON.stringify(data) }).then(checked);
}
function refresh() {
  if (!refreshing) {
    const work = async () => {
      const session = await (await authPost('refresh', {})).json();
      accessToken = session.accessToken;
      state.offline = false;
      remember(session.user);
    };
    const request = navigator.locks
      ? navigator.locks.request('travelmate-auth', { mode: 'exclusive' }, work) : work();
    refreshing = request.finally(() => { refreshing = null; });
  }
  return refreshing;
}

export async function api(path, { method = 'GET', data, blob = false } = {}) {
  const offlineValue = () => !blob && method === 'GET' ? cacheRead(path) : undefined;
  if (state.offline) {
    const saved = offlineValue();
    if (saved !== undefined) return saved;
    throw new RequestError('Cần kết nối mạng để mở mục này.');
  }
  const send = () => network(path, { method, headers: {
    ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
    ...(data === undefined || data instanceof FormData ? {} : { 'Content-Type': 'application/json' })
  }, body: data === undefined || data instanceof FormData ? data : JSON.stringify(data) });
  try {
    let response = await send();
    if (response.status === 401) {
      try { await refresh(); }
      catch (error) {
        if (error.status === 401) {
          forget();
          void render();
        }
        throw error;
      }
      response = await send();
    }
    if ([403, 404].includes(response.status) && /^\/api\/trips\/[0-9a-f-]{36}$/i.test(path)) {
      removeTripCache(path.split('/').at(-1));
    }
    await checked(response);
    if (method === 'DELETE' && /^\/api\/trips\/[0-9a-f-]{36}$/i.test(path)) removeTripCache(path.split('/').at(-1));
    if (response.status === 204) return null;
    if (blob) return response.blob();
    const result = await response.json();
    if (method === 'GET') cacheSave(path, result);
    return result;
  } catch (error) {
    if (error instanceof RequestError && !error.status) {
      state.offline = true;
      updateConnectionBadge();
      const saved = offlineValue();
      if (saved !== undefined) return saved;
    }
    throw error;
  }
}

export function button(label, action, { value, kind = 'secondary', small = false, disabled = false } = {}) {
  return `<button type="button" class="button ${kind} ${small ? 'small' : ''}" data-action="${e(action)}"${value != null ? ` data-value="${e(value)}"` : ''}${disabled ? ' disabled' : ''}>${e(label)}</button>`;
}
export const empty = (title, description = '') => `<div class="empty"><strong>${e(title)}</strong><p>${e(description)}</p></div>`;
export const section = (title, sub = '', actions = '') => `<div class="section-head"><div><h2>${e(title)}</h2>
  ${sub ? `<p class="muted">${e(sub)}</p>` : ''}</div><div class="actions">${actions}</div></div>`;
export function field(label, name, value = '', options = {}) {
  const { type = 'text', required = false, min, max, step, maxlength, accept, placeholder, list, wide = false } = options;
  const attrs = `name="${e(name)}"${required ? ' required' : ''}${min != null ? ` min="${e(min)}"` : ''}${max != null ? ` max="${e(max)}"` : ''}${step != null ? ` step="${e(step)}"` : ''}${maxlength ? ` maxlength="${e(maxlength)}"` : ''}${accept ? ` accept="${e(accept)}"` : ''}${placeholder ? ` placeholder="${e(placeholder)}"` : ''}${list ? ` list="${e(list)}"` : ''}`;
  const input = type === 'textarea' ? `<textarea ${attrs}>${e(value)}</textarea>` :
    `<input type="${e(type)}" ${attrs}${type === 'file' ? '' : ` value="${e(value)}"`}>`;
  return `<label class="field${wide ? ' wide' : ''}"><span>${e(label)}</span>${input}</label>`;
}
export function select(label, name, entries, value = '', wide = false) {
  return `<label class="field${wide ? ' wide' : ''}"><span>${e(label)}</span><select name="${e(name)}">
    ${entries.map(([key, text]) => `<option value="${e(key)}"${String(key) === String(value) ? ' selected' : ''}>${e(text)}</option>`).join('')}</select></label>`;
}
export function modal(title, body, onSubmit, options = {}) {
  const { submit = 'Lưu thay đổi', danger = false, notice = '' } = options;
  if (dialog.open) dialog.close();
  dialog.className = 'dialog';
  dialog.setAttribute('aria-labelledby', 'dialog-title');
  dialog.innerHTML = `<div class="spread"><h2 id="dialog-title">${e(title)}</h2>${button('Đóng', 'close-modal', { kind: 'ghost', small: true })}</div>
    <form class="form">${notice ? `<p class="note">${e(notice)}</p>` : ''}${body}<p class="note error dialog-error" role="alert" hidden></p>
    <div class="actions">${button('Hủy', 'close-modal')}${onSubmit ? `<button type="submit" class="button ${danger ? 'danger' : ''}">${e(submit)}</button>` : ''}</div></form>`;
  $('form', dialog).onsubmit = async event => {
    event.preventDefault();
    if (!onSubmit) return;
    const form = event.currentTarget;
    const errorBox = $('.dialog-error', dialog);
    const submitButton = $('button[type="submit"]', form);
    errorBox.hidden = true;
    submitButton.disabled = true;
    try {
      const afterClose = await onSubmit(form);
      dialog.close();
      if (typeof afterClose === 'function') await afterClose();
    } catch (error) {
      errorBox.textContent = error.message;
      errorBox.hidden = false;
    } finally { submitButton.disabled = false; }
  };
  dialog.showModal();
}

export function confirm(title, message, action) {
  modal(title, `<p>${e(message)}</p>`, action, { submit: 'Xác nhận', danger: true });
}
export async function change(path, method, data, message = 'Đã lưu thay đổi.') {
  const result = await api(path, { method, data });
  if (message) toast(message);
  return result;
}
export const refreshTrip = async () => render();
export async function download(path, name) {
  const data = await api(path, { blob: true });
  const url = URL.createObjectURL(data);
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

const navigation = [
  ['trips', '▤', 'Chuyến đi'], ['notifications', '◌', 'Thông báo'], ['profile', '◎', 'Hồ sơ']
];
const brand = '<div class="brand"><span class="brand-mark" aria-hidden="true">✦</span>TravelMate</div>';

function authScreen() {
  const register = authMode === 'register';
  app.innerHTML = `<div class="auth-layout"><section class="auth-cover">${brand}<span class="contours" aria-hidden="true"></span>
    <h1>Sổ tay chuyến đi của bạn</h1><p>Lên lịch từng ngày, quản lý chi phí và chia sẻ kế hoạch với bạn bè.</p></section>
    <section class="auth-panel"><div class="auth-form"><h2>${register ? 'Tạo tài khoản' : 'Đăng nhập'}</h2>
    ${state.invitation ? '<p class="note">Đăng nhập hoặc đăng ký để mở lời mời chuyến đi.</p>' : ''}
    <form class="form" id="auth-form">${register ? field('Tên hiển thị', 'name', '', { required: true, maxlength: 100 }) : ''}
      <label class="field">Email<input name="email" type="email" autocomplete="username" maxlength="254" required></label>
      <label class="field">Mật khẩu<input name="password" type="password" autocomplete="${register ? 'new-password' : 'current-password'}" ${register ? 'minlength="8"' : ''} maxlength="128" required></label>
      <p class="note error" id="auth-error" role="alert" hidden></p>
      <button type="submit" class="button">${register ? 'Đăng ký' : 'Đăng nhập'}</button>
    </form><div class="actions"><span>${register ? 'Đã có tài khoản?' : 'Chưa có tài khoản?'}</span>
    ${button(register ? 'Đăng nhập' : 'Đăng ký', 'auth-mode', { kind: 'ghost' })}</div></div></section></div>`;
}

function layout(body) {
  const current = state.view === 'trip' ? 'trips' : state.view;
  app.innerHTML = `<div class="shell"><aside class="sidebar">${brand}
    <nav aria-label="Điều hướng chính">${navigation.map(([id, icon, title]) =>
      `<button class="side-link ${current === id ? 'active' : ''}" data-action="view" data-value="${id}">
        <span class="side-icon" aria-hidden="true">${icon}</span>${title}
        ${id === 'notifications' && state.notificationCount ? `<span class="tag">${state.notificationCount}</span>` : ''}</button>`).join('')}</nav>
    <div class="side-footer"><span class="avatar">${e(state.user.name.slice(0, 1).toUpperCase())}</span>
      <span><strong>${e(state.user.name)}</strong><small>${e(state.user.email)}</small></span></div></aside>
    <div class="content"><header class="topbar"><strong>${current === 'trips' ? 'Sổ tay du lịch' : e(navigation.find(([key]) => key === current)?.[2] ?? 'Nhật ký hệ thống')}</strong>
    <div class="actions"><span class="tag warm" id="offline-top" ${state.offline ? '' : 'hidden'}>Ngoại tuyến</span>
    ${button('Đăng xuất', 'logout', { small: true })}</div></header><div class="main">
    ${state.offline ? '<p class="note warn">Đang xem dữ liệu đã lưu trên thiết bị. Thay đổi cần kết nối mạng.</p>' : ''}${body}</div></div></div>`;
}
function updateConnectionBadge() {
  const badge = $('#offline-top');
  if (badge) badge.hidden = !state.offline;
}
export function openTrip(id, tab = 'itinerary') {
  state.view = 'trip';
  state.tripId = id;
  state.tab = tab;
  state.suggestions = [];
  state.places = [];
  state.checklistGroup = '';
  state.checklistStatus = '';
  return render();
}

async function render() {
  const request = ++version;
  if (!state.user) { authScreen(); return; }
  const view = state.view;
  try {
    const html = await views[view]();
    if (version === request && state.user) layout(html);
  } catch (error) {
    if (version !== request || !state.user) return;
    const back = button('Về danh sách chuyến đi', 'view', { value: 'trips' });
    layout(`<p class="note error" role="alert">${e(error.message)}</p><div class="actions">${back}${button('Thử lại', 'retry')}</div>`);
  }
}

async function acceptInvitation() {
  if (!state.invitation || state.offline || !state.user) return false;
  const token = state.invitation;
  try {
    const trip = await api('/api/invitations/accept', { method: 'POST', data: { token } });
    state.invitation = null;
    toast('Đã tham gia chuyến đi.');
    await openTrip(trip.id);
    return true;
  } catch (error) {
    if (error.status !== 403 && error.status !== 0) state.invitation = null;
    toast(error.message);
    return false;
  }
}

async function refreshNotificationCount() {
  if (!state.user || state.offline) return;
  try {
    const notices = await api('/api/notifications');
    const count = notices.filter(item => !item.isRead).length;
    if (count !== state.notificationCount) {
      state.notificationCount = count;
      if (!dialog.open && !busy) await render();
    }
  } catch { /* The notification view shows errors on demand. */ }
}

const actions = {
  'auth-mode': () => { authMode = authMode === 'login' ? 'register' : 'login'; authScreen(); },
  'view': value => { state.view = value; return render(); },
  'retry': () => reconnect(),
  'trip': id => openTrip(id),
  'new-trip': () => openTripForm(),
  'edit-trip': () => openTripForm(state.trip),
  'edit-profile': () => openProfile(),
  'close-modal': () => { if (!$('button[type="submit"]:disabled', dialog)) dialog.close(); },
  'logout': async () => {
    storage.set(signedOutKey, true);
    try { await authPost('logout', {}); } catch { /* Local data is removed immediately below. */ }
    const pending = state.invitation;
    forget();
    state.invitation = pending;
    state.offline = false;
    authMode = 'login';
    dialog.close();
    await render();
  },
  ...features
};

document.addEventListener('click', async event => {
  const target = event.target.closest('button[data-action]');
  if (!target || target.disabled) return;
  const action = actions[target.dataset.action];
  if (busy && !dialog.contains(target)) return;
  if (!action) return;
  busy = true;
  try { await action(target.dataset.value, target); }
  catch (error) { toast(error.message); }
  finally { busy = false; }
});
document.addEventListener('submit', async event => {
  if (event.target.id !== 'auth-form') return;
  event.preventDefault();
  const form = event.target;
  const errorBox = $('#auth-error', form);
  const submit = $('button[type="submit"]', form);
  submit.disabled = true;
  errorBox.hidden = true;
  try {
    const input = Object.fromEntries(new FormData(form));
    const result = await (await authPost(authMode + '?cookie=true', input)).json();
    storage.remove(signedOutKey);
    state.offline = false;
    accessToken = result.accessToken;
    remember(result.user);
    if (!await acceptInvitation()) await render();
    void refreshNotificationCount();
  } catch (error) {
    errorBox.textContent = error.message;
    errorBox.hidden = false;
  } finally { submit.disabled = false; }
});
dialog.addEventListener('cancel', event => {
  if ($('button[type="submit"]:disabled', dialog)) event.preventDefault();
});

async function reconnect() {
  if (!state.user && storage.read(signedOutKey)) return;
  try { await refresh(); }
  catch (error) {
    if (error.status === 401) forget();
    else if (!error.status) {
      state.user ??= storage.read(identityKey);
      state.offline = true;
    } else if (state.user) toast(error.message);
  }
  if (!await acceptInvitation()) await render();
  void refreshNotificationCount();
}

window.addEventListener('online', reconnect);
window.addEventListener('offline', () => {
  state.offline = true;
  if (state.view === 'trip') state.tab = 'itinerary';
  void render();
});
window.addEventListener('storage', event => {
  if (event.key === signedOutKey && event.newValue === 'true') {
    forget();
    dialog.close();
    void render();
  }
});
setInterval(() => {
  if (state.offline && navigator.onLine && state.user && !dialog.open) void reconnect();
  else void refreshNotificationCount();
}, 45_000);
if ('serviceWorker' in navigator) void navigator.serviceWorker.register('/sw.js').catch(() => {});
if (storage.read(signedOutKey)) void render();
else void reconnect();
