/** Small helpers used everywhere. */

export const $ = (id) => document.getElementById(id);

/** Visitors who asked their system for less movement get none. */
export const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;

export const escapeHtml = (text) =>
  String(text).replace(/[&<>"]/g, (character) => `&#${character.charCodeAt(0)};`);

/** Phones get one tall column instead of the 600 x 440 player. */
export const isTall = () => document.body.classList.contains("tall");

/** Focuses without the browser scrolling the fixed layout. */
export const focusQuietly = (element) => element?.focus({ preventScroll: true });

/** Calls the app's own server. Errors carry a message that can be shown as it is. */
export async function api(path, { method = "GET", body, raw, keepalive } = {}) {
  const headers = { "X-Manga-Shelf": "1" };
  if (body) headers["Content-Type"] = "application/json";
  let response;
  try {
    response = await fetch(`/api${path}`, {
      method,
      headers,
      keepalive,
      body: raw ?? (body && JSON.stringify(body)),
    });
  } catch {
    throw Error("Manga Shelf can't be reached. Check your connection.");
  }
  const answer = await response.json().catch(() => null);
  if (response.status === 429) throw Error("That was a lot at once. Wait a minute, then try again.");
  if (!response.ok) throw Error(answer?.error ?? "Something went wrong. Try again in a moment.");
  return answer;
}

/** Shows a small window with one message. */
export function tell(message) {
  $("message-text").textContent = message;
  $("message").hidden = false;
  $("message-ok").focus();
}

/** A pixel progress bar. */
export const bar = (percent) => `<span class="bar"><i style="width:${percent}%"></i></span>`;
