'use strict';
$('codeForm').onsubmit = e => { e.preventDefault(); doing(e.submitter, 'codeSaid', async () => { await ask('first', { code: $('code').value }); await begin(); }); };
const plan = () => ({ plex: document.querySelector('input[name=plex]:checked')?.value || '', backups: $('backups').value.trim(), port: +$('port').value, plexUrl: $('plexUrl').value.trim().replace(/\/+$/, ''), zone: $('zone').value.trim(), language: $('language').value,
  media: [...$('media').querySelectorAll('input:checked')].map(c => c.value) });
function changed() { $('make').hidden = true; $('report').replaceChildren(); $('composeBox').hidden = true; }
$('steps').oninput = changed;

let had = null;
function shelves(p) {
  $('media').replaceChildren(...(p && p.media.length ? p.media.map(m => el('label', { className: 'tick' }, el('input', { type: 'checkbox', value: m.at, checked: !!had?.media.includes(m.at) }), ` ${m.at}`, el('span', { className: 'quiet', textContent: ` (${m.from})${m.readOnly ? '. Plex itself can only read this one' : ''}` })))
    : [el('p', { className: 'quiet', textContent: 'Plex has no folders of films here.' })]));
}
function languages(f) {
  if ($('language').options.length) return;
  $('language').replaceChildren(...f.languages.map(l => el('option', { value: l.code, textContent: l.name })));
  // (what the browser's in is a good guess when the server doesn't say)
  const b = navigator.language.toLowerCase(), mine = f.languages.find(l => l.code.toLowerCase() === b) || f.languages.find(l => l.code === b.split('-')[0]);
  $('language').value = had?.language || f.language || mine?.code || 'en';
  $('languageFrom').textContent = had?.language ? 'As it was set up before. Once Stereo Sound has been saved, it\'s changed on its own tab.' : f.language ? "That's what this server is set to." : mine ? "This server's language couldn't be told, so this is your browser's." : "This server's language couldn't be told, so it's English. Choose yours.";
}

async function look() {
  const f = await ask('plex'); had = f.had; languages(f); shelves(f.all[0]);
  $('found').replaceChildren(...f.all.map((p, i) => el('label', { className: 'choice' }, el('input', { type: 'radio', name: 'plex', value: p.name, checked: i === 0, onchange: () => { $('plexUrl').value = p.url; shelves(p); } }), ` ${p.name} (${p.image})${p.running ? '' : ', stopped'}`,
    ...p.folders.map(x => el('small', { className: 'quiet', textContent: x })),
    p.unnamed ? el('small', { className: 'bad', textContent: "Plex's library is in a volume without a name. When Plex's container is made again (to update it, say), Plex starts with a new one, and StormKeeper has to be set up again to see it." }) : null)));
  say('foundSaid', f.all.length ? '' : f.installed ? "Plex is installed on this machine, not in Docker. Close this setup and install StormKeeper itself instead: the link above has it." : "No Plex container was found. Is Plex running in Docker on this machine? If it's installed instead, use the link above.");
  if (f.windows) { $('backups').placeholder = 'D:\\Backups\\Plex'; $('windowsFolder').hidden = false; }
  if (f.all.length) $('plexUrl').value = f.all[0].url;
  $('browse').hidden = !f.browse; if (!$('zone').value) $('zone').value = f.zone || Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  $('restoreBox').hidden = !f.again;
  $('make').textContent = f.again ? 'Set StormKeeper Up Again' : 'Set Up StormKeeper';
}
// ---- putting a backup back, once StormKeeper is set up
$('showBackups').onclick = e => doing(e.target, 'restoreSaid', async () => {
  const b = await ask('backups');
  $('backupsHere').replaceChildren(...(b.all?.length ? b.all.map(x => el('div', { className: 'item split' }, el('div', {}, el('b', { textContent: `${x.everything ? 'Everything' : 'Databases'}, ${x.when}` }), el('div', { className: x.good ? 'quiet' : 'bad', textContent: [x.size, x.status].filter(Boolean).join(' · ') })),
    el('button', { type: 'button', textContent: 'Restore…', ariaLabel: `Restore ${x.name}`, onclick: e2 => doing(e2.target, 'restoreSaid', async () => {
      const how = await restoreWhat(x.when, x.everything, x.settings, `Anything Plex has recorded since this backup won't be in it. StormKeeper's container is stopped first, so if it's busy, what it's doing is cancelled. The backup is copied and checked with Plex still running, then Plex's container (${b.plex}) is stopped for a moment while the two are swapped. What's there now is kept beside it, so you can go back.`);
      if (!how) return;
      await ask('restore', { name: x.name, ...how }); await restoring();
    }) }))) : [el('p', { className: 'quiet', textContent: 'There are no backups of the databases or of everything yet.' })]));
});
async function restoring() {
  let r; try { r = await ask('restoring'); } catch (e) { say('restoreSaid', e.message); setTimeout(restoring, 3000); return; }
  if (r.none) return;
  $('restoreList').hidden = !!r.busy; $('restoreNow').hidden = !r.busy; for (const c of $('steps').elements) c.disabled = !!r.busy; $('close').disabled = !!r.busy;
  $('restoreText').textContent = r.busy ? '' : r.text; $('restoreText').className = 'last ' + (r.good ? 'good' : 'bad'); say('restoreSaid', '');
  if (!r.busy) return;
  $('restoreStage').textContent = r.stage; $('restoreAmounts').textContent = r.amounts; $('restoreCancel').hidden = !r.canCancel;
  if (r.part == null) $('restoreBar').removeAttribute('value'); else $('restoreBar').value = r.part;
  setTimeout(restoring, 1000);
}
$('restoreCancel').onclick = e => doing(e.target, 'restoreSaid', () => ask('restore-cancel', {}));

$('again').onclick = e => doing(e.target, 'foundSaid', async () => { changed(); await look(); });

browser('browse', 'backups', changed);

$('steps').onsubmit = e => {
  e.preventDefault(); changed();
  doing($('check'), 'checkSaid', async () => {
    const r = await ask('try', plan());
    const line = (good, bad) => el('p', { className: bad ? 'bad' : 'good', textContent: bad ? '✗ ' + bad : '✓ ' + good });
    $('report').replaceChildren(line(`Plex's library can be read (${r.folder})`, r.plex), line('Backups can be written' + (r.free ? ` (${r.free} free)` : ''), r.backups), ...(plan().media.length ? [line('Stereo Sound can change the films in the folders you ticked', r.media)] : []), line('Plex answers', r.address && r.address + ' Only playlist backups need this, and it can be changed later.'));
    $('make').hidden = !!(r.plex || r.backups || r.media);
  });
};
$('compose').onclick = e => { if ($('steps').reportValidity()) doing(e.target, 'checkSaid', async () => { $('composeText').textContent = (await ask('compose', plan())).text; $('composeBox').hidden = false; }); };
$('make').onclick = e => doing(e.target, 'makeSaid', async () => {
  const r = await ask('make', plan());
  $('restoreBox').hidden = $('steps').hidden = true; $('done').hidden = false; $('open').href = `http://${location.hostname}:${r.port}/`; $('open').textContent = $('open').href;
  if (r.code) $('itsCode').textContent = r.code; else $('codeLine').textContent = 'Your password is the one you had.';
});
$('close').onclick = $('close2').onclick = async () => { try { await ask('close', {}); } catch { } for (const id of ['restoreBox', 'steps', 'done', 'close']) $(id).hidden = true; $('closed').hidden = false; };

async function begin() {
  const d = await ask('door'); $('codeBox').hidden = d.inside; $('steps').hidden = $('close').hidden = !d.inside;
  if (d.inside) { try { $('zones').replaceChildren(...Intl.supportedValuesOf('timeZone').map(z => el('option', { value: z }))); } catch { } await look(); await restoring(); }
}
begin().catch(e => { document.querySelector('main').prepend(el('p', { className: 'bad', textContent: e.message })); });
