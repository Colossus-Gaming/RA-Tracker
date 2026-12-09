// Shared by the overlay pages. EventSource reconnects on its own if the app restarts.
function listen(handlers) {
  const events = new EventSource('/events');
  for (const [type, handler] of Object.entries(handlers)) {
    events.addEventListener(type, e => handler(JSON.parse(e.data)));
  }
}

// A picture that fails to load (a missing badge, RetroAchievements down) leaves its place empty: Chromium
// would draw its broken-image icon on stream, even with alt="".
function hideIfBroken(img) {
  img.addEventListener('error', () => img.classList.add('broken'));
  img.addEventListener('load', () => img.classList.remove('broken'));
}
document.querySelectorAll('img').forEach(hideIfBroken);

// textContent, never innerHTML: titles and descriptions come from RetroAchievements.
function make(tag, className, text) {
  const el = document.createElement(tag);
  if (tag === 'img') hideIfBroken(el); // directly, as an alert's card may wait off the page
  if (className) el.className = className;
  if (text !== undefined) el.textContent = text;
  return el;
}

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
