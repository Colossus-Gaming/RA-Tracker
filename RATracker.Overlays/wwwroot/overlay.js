// Shared by the overlay pages. EventSource reconnects on its own if the app restarts.
function listen(handlers) {
  const events = new EventSource('/events');
  for (const [type, handler] of Object.entries(handlers)) {
    events.addEventListener(type, e => handler(JSON.parse(e.data)));
  }
}

// textContent, never innerHTML: titles and descriptions come from RetroAchievements.
function make(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== undefined) el.textContent = text;
  return el;
}

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
