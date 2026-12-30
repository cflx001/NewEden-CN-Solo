"""Compile only the local HUD, dock and personal-ISK adapters using Eden's pinned build compiler."""
import argparse
import hashlib
from pathlib import Path
import runpy
import tempfile
import warnings
import zipfile
import zlib


COMPILER = runpy.run_path(str(Path(__file__).with_name('Build-SkillClient.py')))
UI = 'eve/client/script/ui/'
WALLET = UI + 'shared/neocom/wallet/panels/'
WRAPPERS = {
    UI + 'inflight/shipHud/shipUI.pyj': ('OnOpenView', """
def OnOpenView(self, **kwargs):
    def _eden_original(self, **kwargs):
        pass
    result = _eden_original(self, **kwargs)
    try:
        import eden_solo_hud
        eden_solo_hud.mount(self)
    except Exception:
        import log
        log.LogException('Eden HUD mount')
    return result
"""),
    UI + 'services/sessionChangeWindowOpener.pyj': ('OnSessionChanged', """
def OnSessionChanged():
    def _eden_original():
        pass
    try:
        return _eden_original()
    finally:
        try:
            import eden_solo_hud
            eden_solo_hud.after_session()
        except Exception:
            import log
            log.LogException('Eden lobby check')
"""),
    WALLET + 'personal/personalWalletPanel.pyj': ('Load', """
def Load(self, *args):
    def _eden_original(self, *args):
        pass
    import eden_solo_hud
    try:
        result = _eden_original(self, *args)
    except Exception:
        eden_solo_hud.diagnostic('wallet.personal', True)
        raise
    eden_solo_hud.diagnostic('wallet.personal.ready')
    return result
"""),
    UI + 'shared/container.pyj': ('__ChangeViewMode', """
def __ChangeViewMode(self):
    def _eden_original(self):
        pass
    if self.__class__.__name__ != 'ShipCargo':
        return _eden_original(self)
    import eden_solo_hud
    try:
        result = _eden_original(self)
    except Exception:
        eden_solo_hud.diagnostic('cargo.view', True)
        raise
    eden_solo_hud.diagnostic('cargo.view.ready')
    return result
"""),
    WALLET + 'personal/personalISKPanel.pyj': ('ConstructPanels', """
def ConstructPanels(self):
    def _eden_original(self):
        pass
    import eden_solo_hud
    self.sharesTabs = None
    eden_solo_hud.wallet_pages(self, (OverviewPanel, PersonalTransactionsPanel,
                                      PersonalMarketTransactionsPanel, PersonalSharesPanel, GiveIskPanel))
"""),
    WALLET + 'ISKPanel.pyj': ('OnTabSelect', """
def OnTabSelect(self):
    def _eden_original(self):
        pass
    from eve.client.script.ui.shared.neocom.wallet import walletConst
    if self.panelID != walletConst.PANEL_PERSONALISK:
        return _eden_original(self)
    import eden_solo_hud
    return eden_solo_hud.select_isk(self)
"""),
    UI + 'services/accountsvc.pyj': ('_GetPersonalTransactions', """
def _GetPersonalTransactions(self, year, month):
    def _eden_original(self, year, month):
        pass
    import eden_solo_hud
    records = self.GetAccountMgr().GetTransactions(appConst.accountingKeyCash, year, month, False)
    return eden_solo_hud.wallet_rows(records, GetDerivedTransactions)
"""),
    UI + 'inflight/shipModuleButton/shipmodulebutton.pyj': ('DoActivateRamps', """
def DoActivateRamps(self):
    def _eden_original(self):
        pass
    import eden_solo_hud
    eden_solo_hud.queue_ramps(self)
"""),
    'eve/client/script/parklife/targetMgr.pyj': ('LockTarget', """
def LockTarget(self, tid, autotargeting=0):
    def _eden_original(self, tid, autotargeting):
        pass
    if autotargeting and tid in self.autoTargeting:
        # The server queue owns incoming NPC responses. Native OnTarget still paints completions.
        self.autoTargeting.remove(tid)
        return
    return _eden_original(self, tid, autotargeting)
"""),
    'eve/client/script/environment/invCache.pyj': ('<module>.invCacheContainer.List', """
def List(self, *args, **kw):
    def _eden_original(self, *args, **kw):
        pass
    import eden_solo_hud
    flag = kw.get('flag', args[0] if args else None)
    if flag == 5 and self.key == (session.shipid, None):
        eden_solo_hud.refresh_hold(self)
    return _eden_original(self, *args, **kw)
"""),
    UI + 'shared/agencyNew/contentProviders/baseContentProviderDungeons.pyj': ('GetAllDungeonInstances', """
def GetAllDungeonInstances(self):
    def _eden_original(self):
        pass
    import eden_solo_hud
    page = eden_solo_hud.page_for(self)
    if not page:
        return _eden_original(self)
    if self.dungeonInstances is None:
        eden_solo_hud.diagnostic(page)
        try:
            self.dungeonInstances = eden_solo_hud.directory(self, page)
        except Exception:
            eden_solo_hud.diagnostic(page, True)
            raise
        eden_solo_hud.diagnostic('%s.systems=%d' % (page, len(self.dungeonInstances)))
    return self.dungeonInstances
"""),
    UI + 'shared/agencyNew/contentPieces/signatureSystemContentPiece.pyj': ('_ConstructSiteContentPieces', """
def _ConstructSiteContentPieces(self, dungeonInstances):
    def _eden_original(self, dungeonInstances):
        pass
    import eden_solo_hud
    try:
        return eden_solo_hud.signal_cards(self, dungeonInstances)
    except Exception:
        eden_solo_hud.diagnostic('agency.signals.cards', True)
        raise
"""),
}


# Apply both changes to the same bytecode tree before writing a module.
EXTRA_WRAPPERS = {
    UI + 'inflight/shipModuleButton/shipmodulebutton.pyj': ('IdleRamps', """
def IdleRamps(self):
    def _eden_original(self):
        pass
    self._edenRampRequest = None
    return _eden_original(self)
"""),
    'eve/client/script/parklife/targetMgr.pyj': ('OnTarget', """
def OnTarget(self, what, tid=None, reason=None):
    def _eden_original(self, what, tid, reason):
        pass
    if what in ('edenScan', 'edenCancelScan'):
        import eden_solo_hud
        return eden_solo_hud.response_scan(self, what, tid)
    return _eden_original(self, what, tid, reason)
"""),
}


def build(root, output):
    root = root.resolve()
    output = output.resolve()
    if output.is_relative_to(root) or not (root / '.eden-client-ready').is_file():
        raise ValueError('Choose an isolated development client and a separate output directory')
    original = root / 'tq/code.ccp'
    if hashlib.sha256(original.read_bytes()).hexdigest() != COMPILER['PINNED_SHA256']:
        raise ValueError('Build from an unchanged build 3662168 archive')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp, zipfile.ZipFile(original) as archive:
        work = Path(tmp)
        jobs = []
        files = {}
        for i, (name, (function, adapter)) in enumerate(WRAPPERS.items()):
            source = files[name] = work / ('source-' + str(i))
            source.write_bytes(zlib.decompress(archive.read(name)))
            jobs.append((source.name, function, adapter))
            if name in EXTRA_WRAPPERS:
                jobs.append((source.name,) + EXTRA_WRAPPERS[name])
        extra = 'eden_solo_hud.pyj'
        if extra in archive.namelist():
            raise ValueError('HUD module already present')
        module = Path(__file__).with_name('eden_solo_hud.py').read_text(encoding='utf-8').replace('# coding: utf-8', '').encode('ascii', 'backslashreplace')
        inputs = dict(EXTERNAL_COMPILER=False, JOBS=jobs, MODULE_SOURCE=module,
                      MODULE_OUTPUT=extra, EXTRA_COMPILATIONS=[])
        worker = ''.join(k + ' = ' + repr(v) + '\n' for k, v in inputs.items())
        worker += COMPILER['COMPILATION_WORKER']
        worker += """
def walk(c):
    yield c
    for child in c.co_consts:
        if hasattr(child, 'co_code'):
            for node in walk(child):
                yield node
for path, name, source in JOBS:
    code = marshal.loads(open(path,'rb').read()[8:])
    matches = [node for node in walk(code) if node.co_name == name.rsplit('.',1)[-1]]
    if '.' in name:
        matches = [node for node in matches if node.co_argcount == 1 and node.co_flags & 12 == 12]
    wrapper, native = matches
    assert wrapper.co_argcount == native.co_argcount and wrapper.co_flags & 12 == native.co_flags & 12
    assert not wrapper.co_freevars and not native.co_freevars
"""
        COMPILER['run_compiler'](root, work, worker, None)
        with zipfile.ZipFile(output, 'w') as result, warnings.catch_warnings():
            # The stock archive has duplicate filenames. Copy the actual entries, preserving order and payload.
            warnings.filterwarnings('ignore', message='Duplicate name:', category=UserWarning)
            for info in archive.infolist() + [zipfile.ZipInfo(extra)]:
                name = info.filename
                if name == extra:
                    data = zlib.compress((work / name).read_bytes())
                elif name in files:
                    data = zlib.compress(files[name].read_bytes())
                else:
                    data = archive.read(info)
                result.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), data)
    print(hashlib.sha256(output.read_bytes()).hexdigest().upper(), output)


if __name__ == '__main__':
    cli = argparse.ArgumentParser()
    cli.add_argument('client', type=Path)
    cli.add_argument('output', type=Path)
    args = cli.parse_args()
    build(args.client, args.output)
