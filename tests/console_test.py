r"""Tries the plugin on a console, the whole way: a copy of Silverdash360 1.1.0 installs it from the store, updates to a
later build through it, and the later build no longer lists it.

    python tests/console_test.py --silverdash C:\src\Silverdash360 --console 192.168.1.20 --folder /Hdd1/Apps/Xz-UpdateTest
        --from Silverdash360-Xbox360-1.1.0.zip --to trial\Silverdash360-Xbox360-1.1.1.zip --port 8767
        [--before Silverdash360-Xbox360-1.0.0.zip]

--silverdash is a checkout of Silverdash360, for its tests' debug client and stand-in release server. The console runs
a dashboard with its debug server on; that one only carries files and starts the copy, and is started again at the
end. --folder is new or one an earlier run of this or of Silverdash's tests/release_update.py made (it has a file
named update-test): the 1.1.0 copy goes there, unless it's there already. Nothing is asked of GitHub: a server on this
PC stands in for the release and for the store's package, and the store's index is the test's own.
"""

import argparse
import hashlib
import json
import os
import socket
import sys
import time
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
STORE_ID = 'Digiex/Silverdash360-Updater'
PLUGIN = 'silverdash-updater'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--silverdash', required=True)
    parser.add_argument('--console', required=True)
    parser.add_argument('--folder', required=True)
    parser.add_argument('--from', dest='have', required=True)
    parser.add_argument('--to', required=True)
    parser.add_argument('--port', type=int, default=8767)
    parser.add_argument('--before', help="an earlier release's zip: the copy starts as that and updates itself to --from first, as most consoles got there")
    parser.add_argument('--plugin', default=os.path.join(ROOT, 'src', 'bin', 'Release', 'Plugins', PLUGIN))
    parser.add_argument('--package', help="the plugin's package as it is released (dist\\Silverdash360-Update-<version>.zip), in place of --plugin's folder")
    parser.add_argument('--max', default='1.1.0', help="the entry's maxSilverdash")
    parser.add_argument('--through', choices=('plugin', 'page', 'itself'), default='plugin',
                        help="what begins the update: the plugin's entry in settings; A on Silverdash360's own update page; or the plugin by itself at the start")
    args = parser.parse_args()

    sys.path.insert(0, os.path.join(args.silverdash, 'tests'))
    import release_update as ru
    from release_server import ReleaseServer, sha256_of

    have, to = ru.NAME.match(os.path.basename(args.have)).group(2), ru.NAME.match(os.path.basename(args.to)).group(2)
    target = ru.Console(args.console, args.folder)
    local = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    local.connect((target.host, 9))
    address = local.getsockname()[0]
    local.close()

    work = os.path.join(HERE, 'out')
    os.makedirs(work, exist_ok=True)
    package = os.path.join(work, PLUGIN + '.zip')
    if args.package:
        package = os.path.abspath(args.package)
    with zipfile.ZipFile(package, 'r' if args.package else 'w', zipfile.ZIP_DEFLATED) as z:
        for folder, _, names in os.walk('' if args.package else args.plugin):
            for name in names:
                path = os.path.join(folder, name)
                z.write(path, os.path.relpath(path, args.plugin).replace(os.sep, '/'))

    class Server(ReleaseServer):
        def answer(self, request):
            if request.path == '/store/' + os.path.basename(package):
                return self.send_file(request, (os.path.basename(package), package, os.path.getsize(package), None))
            return super().answer(request)

    server = Server(bind='0.0.0.0', host=address, port=args.port)
    index = {'schema': 1, 'generated': '2026-01-01T00:00:00Z', 'apps': [{
        'id': STORE_ID, 'repoId': 1, 'name': 'Silverdash360 Update', 'version': '1.0.0', 'category': 'plugins', 'format': 'plugin',
        'platform': 'xbox360', 'install': 'Plugins/' + PLUGIN, 'api': 1, 'author': 'Digiex', 'minSilverdash': '1.1',
        'maxSilverdash': args.max, 'summary': 'Updates Silverdash360 1.1.0.',
        'package': {'url': '%s/store/%s' % (server.url, os.path.basename(package)), 'size': os.path.getsize(package), 'sha256': sha256_of(package)},
    }]}
    failed = None
    try:
        if args.before:
            before = ru.NAME.match(os.path.basename(args.before)).group(2)
            ru.say('      putting %s in %s' % (before, target.folder))
            target.stage(args.before)
            target.start()
            ru.leg(target, server, 'Xbox360', before, args.have, have)
        run(ru, target, server, args, have, to, json.dumps(index).encode())
        ru.say('PASS  %s installed the plugin from the store and updated to %s through it' % (have, to))
    except ru.Failed as e:
        failed = str(e)
        ru.say('FAIL  %s' % e)
    finally:
        target.stop()
        server.close()
    return 1 if failed else 0


def wait(what, get, timeout, ru, every=2):
    deadline = time.time() + timeout
    while True:
        try:
            value = get()
        except (OSError, ConnectionError, ValueError):
            value = None
        if value:
            return value
        ru.check(time.time() < deadline, 'not within %d s: %s' % (timeout, what))
        time.sleep(every)


def run(ru, target, server, args, have, to, index):
    entries = ru.entries_of(args.to)
    host_size = os.path.getsize(args.have) and zipfile.ZipFile(args.have).getinfo('default.xex').file_size
    target.connect()
    if target.carrier is None:
        target.carrier = target.call('app.location').get('path')
        ru.check(target.carrier and target.carrier.lower() != target.folder.lower(), 'the dashboard that carries the files runs in %s' % target.carrier)
    if target.size('default.xex') != host_size or ru.MARKER not in target.names():
        ru.say('      putting %s in %s' % (have, target.folder))
        target.stage(args.have)
    else:
        ru.say('      %s has a %s default.xex already' % (target.folder, have))
    ru.check(target.stat('updating.txt') is None, 'updating.txt is left in %s: an update of its own was cut short' % target.folder)
    # What an earlier run of this left: the folder is the test's own.
    for left in ('_release', 'updater', 'Plugins/' + PLUGIN, 'StorePending', 'bak'):
        clear(ru, target, left)
    # A version before this one, as an earlier update leaves it: the job has to clear it, folders and all.
    for folder in ('bak', 'bak/Old', 'bak/Old/Deep'):
        target.call('fs.mkdir', target.folder + '/' + folder)
    for name in ('bak/default.xex', 'bak/Old/a.txt', 'bak/Old/Deep/b.txt'):
        target.send(b'from the version before', name)
    target.call('fs.mkdir', target.folder + '/Data')
    target.send(index, 'Data/store-index.json')
    server.offer(to, [args.to])
    # The plugin begins an update it finds at the start by itself; here it waits for the test's server to be named.
    for name, content in list(ru.KEPT.items()) + [(ru.DEBUG_SERVER, b'on'), ('Data/silverdash-updater.txt', ('\nfrom %s' % server.latest).encode() if args.through == 'itself' else b'*')]:
        target.send(content, name)

    target.start()
    client = ru.client_of(target)
    ru.check(client.call('store.saved') is True, "the copy didn't take the test's index")
    if any(a.get('id') == STORE_ID for a in client.call('store.installed')):
        # An earlier run's install, whose files are gone: the store forgets it.
        client.call('store.uninstall', STORE_ID)
        wait('the store forgetting an earlier install', lambda: not any(a.get('id') == STORE_ID and not a.get('removing') for a in client.call('store.installed')), 60, ru)
    entry = next((a for a in client.call('store.list', STORE_ID) if a['id'] == STORE_ID), None)
    ru.check(entry and not entry.get('cant'), '%s does not list the plugin as installable: %s' % (have, entry))
    client.call('store.install', STORE_ID)
    result = wait('the store installing the plugin', lambda: (lambda s: s['result'] if s['result'] and not s['working'] else None)(client.call('store.status')), 180, ru)
    ru.check(result.startswith('installed'), 'the store did not install it: %s' % result)
    ru.say('      the store: %s' % result)
    ru.check(target.size('Plugins/%s/Assets/updater.xex' % PLUGIN) or target.size('StorePending') is not None or client.call('store.status').get('restart'),
             'the plugin is neither in place nor waiting for a restart')
    pressed = time.time()
    if client.call('store.status').get('restart') or not running(client):
        ru.say('      restarting the copy, as the store asks')
        target.start()
        client = ru.client_of(target)
    if args.through != 'itself':
        state = wait('the plugin running', lambda: running(client), 240, ru)
        ru.say('      the plugin runs: %s' % state)

    # 1.1.0 is told where to look, as its own update test tells it; the page it opens is left.
    if args.through == 'itself':
        ru.say('      the plugin begins by itself')
        # The run that is up now isn't the new version's: one that started after this is.
        pressed = time.time() - client.call('info')['uptimeMs'] / 1000 + 5
    else:
        found = client.call('update.check', have, server.latest)
        ru.check(found.get('found') == 'v' + to, '%s found no update to %s: %s' % (have, to, found))
        pressed = time.time()
    if args.through == 'page':
        # The page the check opened, as a user answers it.
        wait('the update page', lambda: client.call('ui.state').get('page') == 'UpdatePage', 60, ru)
        time.sleep(1)
        try:
            client.call('ui.press', 'a')
        except (OSError, ConnectionError, ValueError):
            pass
        ru.say("      A on the dashboard's own update page")
    elif args.through == 'plugin':
        client.call('ui.back')
        client.call('settings.run', PLUGIN)       # looks, as nothing was found at the start
        wait('the plugin finding the release', lambda: to in (detail(client) or ''), 60, ru)
        ru.say('      the plugin says: %s' % detail(client))
        pressed = time.time()
        try:
            client.call('settings.run', PLUGIN)
        except (OSError, ConnectionError, ValueError):
            pass
    said = None
    while True:
        ru.check(time.time() < pressed + target.install_timeout, 'no run of the new version within %d s: %s (%s)' % (target.install_timeout, said, ru.last_log(target)))
        time.sleep(3)
        try:
            with ru.DebugClient(target.host, target.port, timeout=20) as other:
                # By itself, the copy may start again to compile the plugin first: the job's end tells.
                if args.through == 'itself':
                    if {'update.last', 'update.old'} & set(target.names('updater')):
                        break
                elif other.call('info')['uptimeMs'] / 1000 < time.time() - pressed - 2:
                    break
                now = detail(other)
                if now != said and (said is None or not now or now.split(' ')[0] != said.split(' ')[0]):
                    ru.say('      %s' % now)
                said = now
                ru.check('failed' not in (now or '').lower(), 'the plugin says: %s' % now)
        except (OSError, ConnectionError, ValueError):
            pass
    seconds = time.time() - pressed

    client = ru.client_of(target)
    where = client.call('app.location').get('path') or ''
    ru.check(where.lower() == target.folder.lower(), 'what runs now is in %s' % where)
    count = len(server.asked())
    again = client.call('update.check', to, server.latest)
    ru.check(ru.agent_of(server, count, '/latest') == 'Silverdash360/' + to, 'what runs now calls itself %r' % ru.agent_of(server, count, '/latest'))
    ru.check('found' not in again, '%s still finds an update: %s' % (to, again))
    wrong = [name for name, (size, crc) in sorted(entries.items()) if name not in ru.NOT_INSTALLED and not target.same(name, size, crc)]
    ru.check(not wrong, "%d of the zip's %d files aren't there as the zip has them, such as %s" % (len(wrong), len(entries), ', '.join(wrong[:5])))
    ru.check(target.size('bak/default.xex') == host_size, "bak/default.xex is not %s's" % have)
    ru.check(target.stat('bak/Old') is None, "the version before, in bak, wasn't cleared")
    for name, content in ru.KEPT.items():
        ru.check(target.read(name) == content, "%s, which isn't a build's, was not kept" % name)
    names = target.names('updater')
    log = text(target, 'updater/updater.log')
    # The finished job: update.last as updater.xex leaves it, which a version on the kit's updater renames at its start.
    ru.check(('update.last' in names or 'update.old' in names) and 'update.done' not in names and 'update.job' not in names, 'the updater folder has %s' % sorted(names))
    ru.check(target.stat('_release') is None, '_release is left')
    ru.check('failed' not in log and 'done now' in log, "the updater's log: %s" % log[-400:])
    ru.say('      updater.xex: %s' % log[log.rfind('updater: ', 0, log.find('done now')) + 9:log.find('done now') + 8])

    # The later version: the plugin is still installed and does nothing, and the store no longer lists it.
    state = wait('the plugin loaded by %s' % to, lambda: plugin(client), 60, ru)
    ru.check(state.get('state') in ('Running', 'running') and not state.get('error'), 'the plugin in %s: %s' % (to, state))
    ru.check(state.get('titles') == 0, 'the plugin still lists its app in %s: %s' % (to, state))
    ru.check(client.call('store.saved') is True, "%s didn't take the test's index" % to)
    entry = next((a for a in client.call('store.list', STORE_ID) if a['id'] == STORE_ID), None)
    ru.check(entry and entry.get('fits') is False and entry.get('cant'), '%s still lists the plugin: %s' % (to, entry))
    ru.say('      %s: %s' % (to, entry['cant']))
    ru.say('      %d s from A to the new version answering' % seconds)


def text(target, name):
    """A text file of the copy's, whole: the debug server gives a file a part at a time."""
    size, out = target.size(name) or 0, ''
    while len(out) < size:
        part = target.call('fs.read', target.folder + '/' + name, '4000', str(len(out)))['ascii']
        if not part:
            break
        out += part
    return out


def clear(ru, target, name):
    """Deletes a file, or the files of a folder: the debug server deletes no folders, so those stay, empty."""
    entry = target.stat(name)
    if entry is None:
        return
    if entry.get('directory'):
        for inside in sorted(target.names(name)):
            clear(ru, target, name + '/' + inside)
        return
    target.call('fs.delete', target.folder + '/' + name)
    ru.check(target.stat(name) is None, '%s could not be deleted' % name)


def plugin(client):
    return next((p for p in client.call('plugin.list') if p.get('id') == PLUGIN), None)


def running(client):
    state = plugin(client)
    return state if state and str(state.get('state')).lower() == 'running' else None


def detail(client):
    entry = next((e for e in client.call('settings.entries')['entries'] if e.get('id') == PLUGIN), None)
    return (entry or {}).get('detail')


if __name__ == '__main__':
    sys.exit(main())
