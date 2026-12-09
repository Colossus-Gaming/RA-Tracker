// Shared by the overlay pages. EventSource reconnects on its own if the app restarts.

const query = new URLSearchParams(location.search);

// ?preview: what the app's "Open preview" button opens. The page shows sample data instead of the tracker's, with
// the app's settings still applied live. Without it a page never shows a sample.
const preview = query.has('preview');

// The app's settings for this page, as last pushed (see listen).
let pushed = {};

// An option of the page: its URL parameter wins, so an OBS source set up by URL keeps its look; else the app's
// setting; else the page's default. A URL value is read as the default's type: 0 or false is off for a switch.
function option(name, fallback) {
  if (!query.has(name)) return pushed[name] ?? fallback;
  const value = query.get(name);
  if (typeof fallback === 'number') return value.trim() !== '' && Number.isFinite(Number(value)) ? Number(value) : fallback;
  if (typeof fallback === 'boolean') return value !== '0' && value !== 'false';
  return value;
}

// Listens to the app: handlers by event type. settings = { page, apply } names the page's part of the app's
// overlay settings and the function that applies the options; it runs now, and again whenever they change (the
// app pushes them live, and the host sends the latest to a page that connects).
function listen(handlers, settings) {
  const events = new EventSource('/events');
  if (settings) {
    settings.apply();
    events.addEventListener('settings', e => {
      pushed = JSON.parse(e.data)[settings.page] || {};
      settings.apply();
    });
  }
  for (const [type, handler] of Object.entries(handlers)) {
    if (!preview) events.addEventListener(type, e => handler(JSON.parse(e.data)));
    else if (sample[type]) handler(sample[type]());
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

// ---- Preview: sample data, drawn here so the preview needs no network ----------------------------------------

// A picture in one colour with a word on it, as an SVG data URL.
function picture(hue, letter, width = 64, height = 64) {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">`
    + `<rect width="100%" height="100%" fill="hsl(${hue},60%,45%)"/>`
    + `<text x="50%" y="50%" dy=".35em" text-anchor="middle" font-family="sans-serif" font-weight="700"`
    + ` font-size="${Math.min(width, height) / (1 + letter.length)}" fill="#fff">${letter}</text></svg>`;
  return 'data:image/svg+xml,' + encodeURIComponent(svg);
}

const sample = {
  game() {
    const ago = minutes => new Date(Date.now() - minutes * 60000).toISOString();
    const achievements = [
      ['Into the Woods', 'Clear the first world', 5, ago(5)],
      ['Coin Hoarder', 'Hold 99 coins at once', 10, ago(130)],
      ['Secret Passage', 'Find the hidden exit in World 2', 10, ago(60 * 24 * 3)],
      ['Early Bird', 'Finish World 1 in under five minutes', 25, ago(60 * 24 * 12)],
      ['Castle Crusher', 'Defeat the first castle boss', 25, null],
      ['Sky High', 'Reach the cloud level', 25, null],
      ['Untouchable', 'Beat a castle without taking damage', 50, null],
      ['The End', 'Finish the game', 50, null],
    ].map(([title, description, points, earnedAt], i) => ({
      id: i + 1, title, description, points, trueRatio: points * 2, badge: picture(i * 45, title[0]), earnedAt, set: null, setType: 'Core',
    }));
    const earned = achievements.filter(a => a.earnedAt);
    const sum = (list, key) => list.reduce((total, a) => total + a[key], 0);
    return {
      id: 0, title: 'Sample Adventure', console: 'SNES/Super Famicom', icon: picture(210, 'S', 96, 96),
      earned: earned.length, total: achievements.length,
      earnedPoints: sum(earned, 'points'), totalPoints: sum(achievements, 'points'),
      earnedTruePoints: sum(earned, 'trueRatio'), totalTruePoints: sum(achievements, 'trueRatio'),
      percent: 100 * earned.length / achievements.length,
      publisher: 'Sample Publisher', developer: 'Sample Developer', genre: 'Platformer', released: '1991',
      images: { boxArt: picture(30, 'Box', 300, 420), title: picture(260, 'Title', 512, 448), ingame: picture(120, 'Play', 512, 448) },
      sets: [], achievements,
    };
  },
  user: () => ({ name: 'SamplePlayer', points: 54321, truePoints: 98765, rank: 1234, motto: '', picture: picture(300, 'P') }),
  focus() { return this.game().achievements.find(a => !a.earnedAt); },
};
