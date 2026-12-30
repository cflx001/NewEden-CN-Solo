# coding: utf-8
"""UI adapters for the isolated Eden Build 3662168 client. No targeting or weapon calls."""
import blue
import log
import uthread
from carbonui import uiconst
from carbonui.primitives.container import Container
from carbonui.primitives.fill import Fill
from eve.client.script.ui.control.eveLabel import EveLabelMedium


def diagnostic(stage, failure=False):
    # Launcher sessions have no console. Log only fixed stage names, counts and call sites.
    try:
        import os
        import sys
        import time
        folder = os.path.join(os.environ['LOCALAPPDATA'], 'Eden', 'ClientLogs')
        if not os.path.isdir(folder):
            os.makedirs(folder)
        path = os.path.join(folder, 'solo-%s.log' % os.getpid())
        if os.path.isfile(path) and os.path.getsize(path) >= 1048576:
            return
        parts = [time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), stage]
        if failure:
            kind, error, frame = sys.exc_info()
            parts.append(kind.__name__)
            if isinstance(error, KeyError) and len(error.args) == 2 and error.args[0] == 'RecordNotFound':
                parts.append('missing=%d' % error.args[1])
            while frame is not None and len(parts) < 40:
                code = frame.tb_frame.f_code
                parts.append('%s:%s:%s' % (os.path.basename(code.co_filename), frame.tb_lineno, code.co_name))
                frame = frame.tb_next
        with open(path, 'ab') as output:
            output.write((' '.join(parts) + '\n').encode('ascii', 'replace'))
    except Exception:
        pass


def queue_ramps(button):
    # The native worker unconditionally turns the ramp on. A lethal first shot can deliver
    # both events before the scheduled worker runs. IdleRamps invalidates this request.
    if button.ramp_active:
        return
    request = object()
    button._edenRampRequest = request

    def run():
        if button.destroyed:
            return
        if button._edenRampRequest is not request:
            diagnostic('module.ramp.superseded')
            return
        button._edenRampRequest = None
        if not button.ramp_active:
            button.DoActivateRampsThread()

    uthread.new(run)


def response_scan(manager, what, tid):
    # The server already owns a pending scan. Start only native audio, state and bracket
    # feedback. The ordinary OnTarget('add') is still the only successful completion.
    try:
        if what == 'edenScan':
            if tid not in manager.targeting and tid not in manager.GetTargets():
                manager.StartLockTarget(tid, 1)
                diagnostic('response.scan.start')
        elif tid in manager.targeting:
            manager.FailLockTarget(tid)
            diagnostic('response.scan.cancel')
    except Exception:
        diagnostic('response.scan', True)
        log.LogException('Eden response scan feedback')


def _button(parent, name, align, left, top, width, height, callback):
    body = Container(parent=parent, name=name, align=align, left=left, top=top, width=width, height=height,
                     idx=0, state=uiconst.UI_NORMAL)
    body.surface = Fill(bgParent=body, color=(0.12, 0.15, 0.19, 0.98), state=uiconst.UI_DISABLED)
    body.caption = EveLabelMedium(parent=body, align=uiconst.CENTER, idx=0, state=uiconst.UI_DISABLED)
    body.OnClick = callback
    return body


class FireSwitch(object):
    def __init__(self, parent):
        self.busy = False
        self.owner = None
        self.value = None
        # Under the left bank of controls, outside the 185px centre disc and the three module rows.
        self.button = _button(parent, 'edenAutoFire', uiconst.CENTERBOTTOM, -160, 3, 112, 24, self.click)
        self.button.GetMenu = self.menu
        self._paint(None)
        uthread.new(self._watch)

    def _identity(self):
        return session.charid, session.shipid

    def _paint(self, value):
        self.value = value
        if value is True:
            text, color = u'开', (0.015, 0.47, 0.23, 0.98)
        elif value is False:
            text, color = u'关', (0.18, 0.21, 0.25, 0.98)
        else:
            text, color = u'同步中', (0.56, 0.31, 0.035, 0.98)
        self.button.surface.SetRGBA(*color)
        self.button.caption.text = u'自动集火  ' + text
        self.button.hint = (u'自动集火  ' + text + u'<br>炮台、定向导弹、矿石、冰、气云和已放出的采矿无人机。'
                            u'<br>高安绿灯不自动攻击玩家。右键开关自动回应锁定，ESC 调整数量，每 5 秒补位。'
                            u'<br>手动停火后，解除全部锁定再锁定可恢复。')

    def menu(self, *args):
        count = int(settings.user.ui.Get('autoTargetBack', 0) or 0)
        label = u'关闭自动回应锁定（当前 %d）' % count if count else u'开启自动回应锁定（按舰船上限，最多 12）'
        return [(label, self.set_response, (0 if count else 12,))]

    def set_response(self, count):
        settings.user.ui.Set('autoTargetBack', count)
        self.sync()

    def _watch(self):
        while not self.button.destroyed:
            self.sync()
            blue.pyos.synchro.SleepWallclock(2500)

    def click(self, *args):
        if not self.busy and not self.button.destroyed:
            if self.owner != self._identity() or self.value is None:
                self.sync()
            else:
                self.sync(not self.value)

    def sync(self, desired=None):
        if self.busy or self.button.destroyed:
            return
        self.busy = True
        try:
            who = self._identity()
            if who != self.owner or desired is not None:
                self._paint(None)
            if not all(who):
                return
            remote = sm.RemoteSvc('edenAutoFire')
            if desired is None:
                limit = settings.user.ui.Get('autoTargetBack', 0)
                reply = remote.GetEnabled(who[0], max(0, min(12, int(limit or 0))))
            else:
                reply = remote.SetEnabled(who[0], desired)
            if self.button.destroyed:
                return
            if who == self._identity() and type(reply) in (int, bool) and reply in (0, 1):
                self.owner = who
                if self.value is not bool(reply):
                    self._paint(bool(reply))
            else:
                self._paint(None)
        except Exception:
            if not self.button.destroyed:
                self._paint(None)
            if desired is not None:
                log.LogException('Eden HUD switch was not acknowledged')
        finally:
            self.busy = False


def mount(ship_ui):
    parent = ship_ui.hudContainer
    current = getattr(parent, 'edenSwitch', None)
    if not current or current.button.destroyed:
        parent.edenSwitch = FireSwitch(parent)


_dock_generation = 0
_last_dock = None


def _dock():
    station = session.stationid
    structure = session.structureid
    if station or (structure and structure != session.shipid):
        return session.charid, station, structure


def after_session():
    global _dock_generation, _last_dock
    dock = _dock()
    if dock == _last_dock:
        return
    _last_dock = dock
    _dock_generation += 1
    if dock:
        uthread.new(_restore_lobby, dock, _dock_generation)


def _restore_lobby(dock, generation):
    from eve.client.script.ui.shared import dockedUI
    from eve.client.script.ui.shared.dockedUI.lobbyWnd import LobbyWnd
    for delay in (700, 1200, 2400):
        blue.pyos.synchro.SleepWallclock(delay)
        if generation != _dock_generation or dock != _dock():
            return
        try:
            if sm.GetService('viewState').IsCurrentViewSecondary():
                continue
            wnd = LobbyWnd.GetIfOpen()
            if wnd is None or wnd.destroyed:
                dockedUI.OpenLobbyWnd()
                wnd = LobbyWnd.GetIfOpen()
            if wnd and not wnd.destroyed:
                if wnd.IsMinimized():
                    wnd.Maximize()
                if not wnd.display:
                    wnd.display = True
                return
        except Exception:
            log.LogException('Eden dock lobby not ready')


def refresh_hold(container):
    # An old window may still have the previous location's container, including a cached empty flag.
    identity = (session.charid, session.shipid, session.locationid, session.stationid, session.structureid)
    if container.__dict__.get('_edenCargoIdentity') == identity:
        return
    broker = container.broker
    fresh = broker.GetInventoryFromId(session.shipid)
    if fresh is not container:
        container.moniker = fresh.moniker
    # Replace only flag 5, keeping fitted charges, other bays, and in-flight inventory locks intact.
    for item_id, item in container.cachedItems.items():
        if item.flagID == 5:
            del container.cachedItems[item_id]
    container.listed.discard(5)
    container.__dict__['_edenCargoIdentity'] = identity


def wallet_rows(records, derive):
    result = []
    for row in records:
        result.append(row)
        try:
            result.extend(derive(row))
        except Exception:
            # Malformed optional tax metadata must not discard a real journal entry or its neighbours.
            log.LogException('Eden wallet derived metadata')
    return result


def wallet_pages(panel, classes):
    # Instantiate the native widgets only as their tabs are shown. A chart or transfer form
    # cannot abort the construction of the journal and market tabs.
    def slot(factory, index):
        host = Container(parent=panel, align=uiconst.TOALL, state=uiconst.UI_HIDDEN)
        host.page = None

        def show():
            try:
                if host.page is None or host.page.destroyed:
                    host.page = factory(parent=host, align=uiconst.TOALL, state=uiconst.UI_PICKCHILDREN)
                action = getattr(host.page, 'OnTabSelect', None) or getattr(host.page, 'LoadPanel', None)
                if action:
                    action()
            except Exception:
                diagnostic('wallet.tab.%d' % index, True)
                log.LogException('Eden native wallet tab %d' % index)
                host.Flush()
                host.page = None
                if index == 0:
                    panel.tabGroup.SelectByIdx(1, False)
                else:
                    EveLabelMedium(parent=host, align=uiconst.CENTER, text=u'此页加载失败，请重新选择标签。')
        host.OnTabSelect = show
        return host

    attributes = ('overviewPanel', 'transactionsPanel', 'marketTransactionsPanel', 'sharesPanel', 'giveIskPanel')
    for index, name in enumerate(attributes):
        setattr(panel, name, slot(classes[index], index))


def select_isk(panel):
    if getattr(panel, '_edenSelecting', False):
        return
    panel._edenSelecting = True
    try:
        if not panel.isInitialized:
            panel.ConstructLayout()
            panel.isInitialized = True
            panel.tabGroup.SelectByIdx(1, False)
        else:
            selected = panel.tabGroup.GetSelectedPanel()
            if selected is None:
                panel.tabGroup.SelectByIdx(1, False)
            elif hasattr(selected, 'OnTabSelect'):
                selected.OnTabSelect()
    except Exception:
        diagnostic('wallet.isk', True)
        raise
    finally:
        panel._edenSelecting = False


def page_for(provider):
    if provider.__class__.__name__ == 'ContentProviderSignatures':
        return 'GetSoloSignatures'
    return {'combat_anomalies': 'GetSoloCombat', 'ore_anomalies': 'GetSoloOre'}.get(
        getattr(provider, 'DUNGEON_TRACKER_ID', None))


class Listing(object):
    # Preview IDs are negative and scoped to this view. Never inject them into the scanner.
    signalStrength = 0.0
    position = None
    targetID = None
    allowedTypes = None

    def __init__(self, system, page, values):
        slot, self.dungeonID, self.dungeonNameID, self.difficulty, self.factionID, self.scanStrengthAttribute = values
        self.wormholeType = None
        if self.scanStrengthAttribute == 1908:
            # The wire sends the wormhole type in place of a dungeon for these contacts.
            self.wormholeType, self.dungeonID = self.dungeonID, 0
        self.siteID = self.instanceID = -(long(system) * 1000000000 + slot + 1)
        self.archetypeID = 27 if page == 'GetSoloOre' else 24

    def GetName(self):
        if self.wormholeType:
            import evetypes
            return evetypes.GetName(self.wormholeType)
        import localization
        return localization.GetByMessageID(self.dungeonNameID)

    def IsAccurate(self):
        return False


def directory(provider, page):
    service = sm.RemoteSvc('dungeonInstanceCacheMgr')
    remote = getattr(service, page)()
    data = {}
    for system, sites in remote.iteritems():
        data[system] = [Listing(system, page, row) for row in sites]
    if page == 'GetSoloSignatures':
        # Read the already published snapshot. UpdateSignalTracker here invalidates our own provider.
        if not getattr(session, 'solarsystemid', None):
            return data
        local = sm.GetService('sensorSuite').GetSignatures() or []
        rows = data.setdefault(session.solarsystemid2, [])
        for signal in local:
            if signal.IsAccurate():
                for index, candidate in enumerate(rows):
                    if isinstance(candidate, Listing) and candidate.dungeonNameID == (getattr(signal, 'dungeonNameID', None) or 0):
                        rows[index] = signal
                        break
                else:
                    rows.append(signal)
        if not rows:
            data.pop(session.solarsystemid2, None)
    else:
        # Preserve real positions, scanner target IDs, sovereignty fields and local navigation.
        for system, sites in provider._tracker.get_sites().iteritems():
            real = [site for site in sites if site is not None]
            if real:
                data[system] = real
    return data


def signal_cards(owner, rows):
    cards = []
    for row in rows or ():
        if row is None:
            continue
        card = owner._ConstructSiteContentPiece(row)
        if isinstance(row, Listing):
            card.GetMenu = owner.GetMenu
        cards.append(card)
    return cards
