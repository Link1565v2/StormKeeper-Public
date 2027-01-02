'use strict';
/** A dialog with these in it: answers what a button was given, or null for Cancel. `check` may stop it with a reason. */
function panel(title, inside, answers, check) {
  return new Promise(done => {
    const said = el('p', { className: 'said bad' }), d = el('dialog', { className: 'wide' }, el('h2', { textContent: title }), ...inside, said);
    const end = v => { d.close(); d.remove(); done(v); };
    d.append(el('div', { className: 'row' }, ...answers.map(([name, value], i) => el('button', { type: 'button', textContent: name, className: i ? '' : 'main', onclick: () => { const no = value !== null && check ? check() : ''; if (no) said.textContent = no; else end(value); } }))));
    d.oncancel = () => end(null);
    document.body.append(d); d.showModal();
  });
}
const tick = (text, checked, more) => { const box = el('input', { type: 'checkbox', checked, ...more }); return { box, row: el('label', { className: 'tick' }, box, ' ' + text) }; };
/** Which part of a backup, and how: also the setup page's. */
async function restoreWhat(when, everything, hasSettings, note) {
  const pick = (value, text, on, off) => { const box = el('input', { type: 'radio', name: 'what', value, checked: on, disabled: off }); return { box, row: el('label', { className: 'tick' }, box, ' ' + text) }; };
  const some = pick('some', 'Databases only (libraries, watch history, playlists)', true), all = pick('all', "Everything in Plex's data folder", false, !everything);
  const set = tick("Plex's settings and sign-in too", hasSettings, { disabled: true }), anyway = tick('Go ahead even if the check finds a fault in the library', false);
  set.row.classList.add('inner');
  some.box.onchange = all.box.onchange = () => { set.box.disabled = !all.box.checked || !hasSettings; };
  const yes = await panel(`Restore the Backup From ${when}`, [some.row, all.row, set.row, el('p', { className: 'quiet', textContent: "Without the settings, Plex keeps the name, sign-in and settings it has now." }), anyway.row, el('p', { textContent: note })], [['Restore', true], ['Cancel', null]]);
  return yes && { everything: all.box.checked, settings: set.box.checked, anyway: anyway.box.checked };
}

/** The Restore… button of a backup. */
async function restore(x) {
  if (x.kind === 'Playlists') return restoreLists(x);
  const b = await ask('restore-look', { name: x.name });
  if (b.container) {
    await panel('Restore in Docker', [el('p', { textContent: "Putting this back means stopping Plex's container for a moment, which StormKeeper itself isn't allowed to do. Its setup page can:" }),
      el('p', { textContent: '1. Start the setup again, as you did at first (on Windows, leave out the part with /host):' }),
      el('pre', { textContent: 'docker run --rm -it --stop-timeout 300 -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock -v /:/host:ro ghcr.io/link1565v2/stormkeeper setup' }),
      el('p', { textContent: `2. Open port 8771 in your browser, and under “Put a Backup Back” choose the one from ${b.when}.` })], [['OK', null]]);
    return;
  }
  if (b.missing) throw new Error(b.missing);
  const how = await restoreWhat(b.when, b.everything, b.settings, "Anything Plex has recorded since this backup won't be in it. The backup is copied and checked first, with Plex still running. Then Plex is stopped for a moment while the two are swapped. What's there now is kept beside it, so you can go back.");
  if (!how) return;
  await ask('restore', { name: x.name, ...how });
  location.hash = 'status'; await status();
}

async function restoreLists(x) {
  const r = await ask('playlists-in', { name: x.name });
  const good = r.lists.filter(l => !l.error), bad = r.lists.filter(l => l.error);
  if (!good.length) throw new Error(bad.length ? 'None of the playlists in that backup could be read.' : 'There are no playlists in that backup.');
  const rows = good.map(l => ({ l, ...tick(`${l.title} (${l.items.toLocaleString()} ${l.items === 1 ? 'item' : 'items'}${l.type === 'audio' ? '' : ', ' + l.type}${l.smart ? ', was a smart playlist: comes back as an ordinary one' : ''})`, false) }));
  const chosen = () => rows.filter(o => o.box.checked).map(o => o.l.file);
  const every = el('button', { type: 'button', textContent: 'Tick All', onclick: () => { const on = rows.some(o => !o.box.checked); for (const o of rows) o.box.checked = on; } });
  if (!await panel('Restore Playlists', [el('p', { className: 'quiet', textContent: "Each is made as a new playlist. What's in Plex now is never changed: a name that's taken gets a number." }), every, el('div', { className: 'scroll' }, ...rows.map(o => o.row), ...bad.map(l => el('p', { className: 'bad', textContent: `${l.file} couldn't be read: ${l.error}` })))],
    [['Find Their Items', true], ['Cancel', null]], () => chosen().length ? '' : 'Tick at least one playlist.')) return;
  say('listSaid', "Looking for what's in them. The Status tab shows how far it is.", true);
  const f = await ask('playlists-find', { id: r.id, files: chosen() });
  say('listSaid', '');
  const asks = f.ask.map(a => ({ a, box: el('select', { ariaLabel: a.display }, el('option', { value: '', textContent: 'Leave it out' }), ...a.options.map(o => el('option', { value: o.key, textContent: o.name }))) }));
  const sums = f.lists.map(l => el('p', {}, el('b', { textContent: l.title }), `: ${l.sure.toLocaleString()} found` + (l.ask ? `, ${l.ask.toLocaleString()} to choose` : '') + (l.none ? `, ${l.none.toLocaleString()} not in Plex` : '')));
  if (!await panel('Restore Playlists', [...sums, ...(asks.length ? [el('p', { textContent: "These weren't certain. Choose what each one is, or leave it out:" })] : []),
    el('div', { className: 'scroll' }, ...asks.map(o => el('div', { className: 'item' }, el('b', { textContent: o.a.display }), el('div', { className: 'quiet', textContent: `${o.a.list} · ${o.a.path}` }), o.box)))], [['Make the Playlists', true], ['Cancel', null]])) return;
  const m = await ask('playlists-make', { id: r.id, choices: Object.fromEntries(asks.filter(o => o.box.value).map(o => [o.a.at, o.box.value])) });
  await panel('Restore Playlists', [el('p', { className: 'last', textContent: m.text }), ...(m.left ? [el('p', { textContent: 'What was left out:' }), el('pre', { textContent: m.left })] : [])], [['OK', null]]);
}
