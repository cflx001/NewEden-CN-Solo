"""Headless smoke test of actual Build 3662168 bytecode with CarbonUI/remote stand-ins. Never launch a client."""
import hashlib
import runpy
import sys
import tempfile
import zipfile
import zlib
from pathlib import Path

PY27_TEST = r"""
import sys, marshal
def stub(name):
    if name in sys.modules:
        return sys.modules[name]
    obj = type(sys)(name)
    sys.modules[name] = obj
    if '.' in name:
        setattr(stub(name.rsplit('.',1)[0]),name.rsplit('.',1)[1],obj)
    return obj

class Box(object):
    def __init__(self, **kw):
        self.children = []
        self.destroyed = False
        self.display = kw.get('state') != 'UI_HIDDEN'
        self.__dict__.update(kw)
        if 'parent' in kw:
            self.parent.children.append(self)
    def Flush(self):
        self.children = []
    def SetRGBA(self,*args):
        self.rgba = args
    def IsMinimized(self):
        return self.mini
    def Maximize(self):
        self.mini = False

u = stub('carbonui.uiconst')
for attr in 'CENTERBOTTOM CENTERLEFT CENTERRIGHT TOTOP TOALL CENTER UI_PICKCHILDREN UI_NORMAL UI_DISABLED UI_HIDDEN'.split():
    setattr(u,attr,attr)
stub('carbonui.primitives.fill').Fill = Box
stub('carbonui.primitives.container').Container = Box
stub('carbonui.control.scrollContainer').ScrollContainer = Box
stub('eve.client.script.ui.control.eveLabel').EveLabelMedium = Box
stub('eve.common.lib.appConst').accountingKeyCash = 1000
stub('eve.client.script.ui.shared.neocom.wallet.walletConst').PANEL_PERSONALISK = 'isk'
notes, tasks, opened, requests = [], [], [], []
stub('log').LogException = notes.append
stub('blue').pyos = Box(synchro=Box(SleepWallclock=lambda n: None))
stub('uthread').new = lambda *args: tasks.append(args)
session = Box(charid=91,shipid=123,stationid=None,structureid=None)
state = {91: False, 92: True}
class Remote(object):
    fail = False
    change = False
    secondary = False
    def RemoteSvc(self,name):
        assert name in ('account','edenAutoFire')
        return self
    def GetService(self,name):
        return self
    def GetEnabled(self,pilot,limit=0):
        self.limit=limit
        if self.fail:
            raise ValueError()
        if self.change:
            session.charid = 92
        return state[pilot]
    def SetEnabled(self,pilot,value):
        assert pilot == session.charid
        requests.append((pilot, value))
        state[pilot] = value
        return self.GetEnabled(pilot)
    def IsCurrentViewSecondary(self):
        return self.secondary
    def GetCashBalance(self, flag):
        assert flag==0
        return 303518627686.32
    def GetTransactions(self,*args):
        assert args == (1000,None,None,False)
        return [Box(entryTypeID=141,amount=-30.,balance=200.,transactionDate=134430210937054397L)]*41 + [Box()]
    def GetRefTypeKeyByID(self,entry):
        return Box(entryTypeName=u'Trade')

sm = Remote()
hud = stub('eden_solo_hud')
hud.session, hud.sm = session, sm
preferences = {'autoTargetBack':10}
hud.settings = Box(user=Box(ui=Box(Get=preferences.get,Set=preferences.__setitem__)))
exec marshal.loads(open('hud', 'rb').read()[8:]) in hud.__dict__
stages = []
hud.diagnostic = lambda stage, failure=False: stages.append((stage, failure))
ui = Box(hudContainer=Box())
hud.mount(ui)
hud.mount(ui)
switch = ui.hudContainer.edenSwitch
button = switch.button
assert button.surface.bgParent is button and button.caption.idx == 0 and button.caption.state == u.UI_DISABLED
assert len(ui.hudContainer.children)==1 and button.state == u.UI_NORMAL
assert switch.value is None and u'\u540c\u6b65' in button.caption.text
switch.sync()
assert sm.limit==10
assert switch.value is False and u'\u5173' in button.caption.text
for expected in (0,12):
    label,callback,argv=button.GetMenu()[0]
    callback(*argv)
    assert sm.limit == expected and preferences['autoTargetBack'] == expected
base = button.surface.rgba
button.OnClick()
assert requests == [(91, True)] and switch.value is True and button.surface.rgba != base
assert u'\u5f00' in button.caption.text and u'\u81ea\u52a8\u96c6\u706b' in button.caption.text
button.OnClick()
assert not switch.value and button.surface.rgba == base
sm.fail = True
switch.sync()
assert switch.value is None
button.OnClick()
assert len(requests) == 2
sm.fail = False
sm.change = True
switch.sync()
assert switch.value is None and session.charid == 92
sm.change = False
switch.sync()
assert switch.value
session.shipid = 456
button.OnClick()
assert len(requests) == 2 and switch.owner == (92,456)
button.destroyed = True
switch.sync()
hud.mount(ui)
assert ui.hudContainer.edenSwitch is not switch
tasks[:] = []
dock = stub('eve.client.script.ui.shared.dockedUI')
lobby = stub('eve.client.script.ui.shared.dockedUI.lobbyWnd')
dock.OpenLobbyWnd = lambda: opened.append(Box(mini=True,display=False))
lobby.LobbyWnd = Box(GetIfOpen=lambda: opened[-1] if opened else None)
def run():
    f = tasks.pop(0)
    f[0](*f[1:])
session.stationid=60003760
hud.after_session()
hud.after_session()
assert len(tasks)==1
run()
assert len(opened)==1 and opened[-1].display and not opened[-1].mini
session.stationid=None
session.structureid=2000000000933L
hud.after_session()
session.structureid=None
hud.after_session()
run()
assert len(opened)==1
session.structureid=2000000000933L
hud.after_session()
opened[-1].destroyed=True
run()
assert len(opened)==2
sm.secondary=True
session.structureid+=1
hud.after_session()
run()
assert len(opened)==2
assert not notes, notes
session.locationid=30000240
session.structureid=None
cargo = Box(listed=set([5,27]),cachedItems={1:Box(flagID=5),2:Box(flagID=27)},key=(456,None))
calls=[]
def get_ship(ship):
    calls.append(ship)
    return Box(moniker='new')
cargo.broker=Box(GetInventoryFromId=get_ship)
hud.refresh_hold(cargo)
assert calls==[456] and cargo.moniker=='new' and cargo.listed==set([27]) and cargo.cachedItems.keys()==[2]
cargo.listed.add(5)
hud.refresh_hold(cargo)
assert len(calls)==1 and 5 in cargo.listed
session.structureid=2000000000933L
hud.refresh_hold(cargo)
assert len(calls)==2 and 5 not in cargo.listed
def derive(row):
    if row==2:
        raise ValueError('invalid optional metadata')
    return [row*10]
assert hud.wallet_rows([1,2,3],derive)==[1,10,2,3,30]
assert len(notes)==1
notes[:]=[]
opened=[]
def tab(i):
    def make(**kw):
        if i==0:
            raise ValueError('chart unavailable')
        return Box(OnTabSelect=lambda:opened.append(i),**kw)
    return make
panel=Box(isInitialized=False)
panel.ConstructLayout=lambda:hud.wallet_pages(panel,[tab(i) for i in range(5)])
panel.tabGroup=Box(SelectByIdx=lambda i,s:panel.children[i].OnTabSelect(),GetSelectedPanel=lambda:panel.children[1])
hud.select_isk(panel)
assert opened==[1] and len(panel.children)==5 and panel.isInitialized
panel.overviewPanel.OnTabSelect()
panel.marketTransactionsPanel.OnTabSelect()
assert opened==[1,1,2] and len(notes)==1 and not hasattr(panel,'edenJournal')
notes[:]=[]
class ContentProviderSignatures(object):
    dungeonInstances=None
class Directory(object):
    def RemoteSvc(self,service):
        assert service=='dungeonInstanceCacheMgr'
        return self
    def GetService(self,service):
        assert service=='sensorSuite'
        return self
    def GetSignatures(self):
        return []
    def GetSoloSignatures(self):
        return {42:[(0,122,120,3,1,209)],43:[(1,123,121,2,2,208)]}
    GetSoloCombat=GetSoloOre=GetSoloSignatures
hud.sm=Directory()
session.solarsystemid2=42
session.solarsystemid=42
provider=ContentProviderSignatures()
assert hud.page_for(provider)=='GetSoloSignatures'
data=hud.directory(provider,'GetSoloSignatures')
hole=hud.Listing(42,'GetSoloSignatures',(300000,30831,0,1,0,1908))
assert hole.wormholeType==30831 and hole.dungeonID==0 and hole.siteID<0
session.solarsystemid=None
assert 43 in hud.directory(provider,'GetSoloSignatures')
session.solarsystemid=42
assert set(data)==set([42,43]) and data[43][0].dungeonID==123
assert not data[42][0].IsAccurate() and data[42][0].targetID is None
cards=hud.signal_cards(Box(_ConstructSiteContentPiece=lambda row:Box(site=row),GetMenu=lambda:[]),data[43])
assert len(cards)==1 and cards[0].GetMenu()==[]
for name in ('ore_anomalies','combat_anomalies'):
    actual=Box(siteID=33)
    provider=Box(DUNGEON_TRACKER_ID=name,_tracker=Box(get_sites=lambda:{42:[actual]}))
    data=hud.directory(provider,hud.page_for(provider))
    assert data[42][0] is actual and data[43][0].dungeonNameID==121
assert hud.page_for(Box(DUNGEON_TRACKER_ID='ice_belts')) is None
hud.sm=sm
def wrapper(name, action):
    g = dict(session=session, sm=sm, action=action)
    exec compile(adapters[name], 'test-adapter', 'exec') in g
    return g[name]
assert wrapper('OnOpenView', lambda x,**kw: 17)(ui, hello=True) == 17
corp = Box(panelID='corp')
assert wrapper('OnTabSelect',lambda x: 5)(corp)==5
targetMgr=Box(autoTargeting=[11])
target = wrapper('LockTarget',lambda x: 7)
assert target(targetMgr,11,1) is None and not targetMgr.autoTargeting
assert target(targetMgr,11,0)==7
assert not notes, notes
scan = wrapper('OnTarget', lambda owner: 'native')
started, failed = [], []
def begin(tid, auto):
    assert auto == 1
    started.append(tid)
    targetMgr.targeting[tid] = 1
def cancel(tid):
    failed.append(tid)
    del targetMgr.targeting[tid]
targetMgr.targeting = {}
targetMgr.GetTargets = lambda: {88:1}
targetMgr.StartLockTarget = begin
targetMgr.FailLockTarget = cancel
scan(targetMgr,'edenScan',88)
scan(targetMgr,'edenScan',11)
scan(targetMgr,'edenScan',11)
assert started == [11] and not failed and scan(targetMgr,'add',11) == 'native'
scan(targetMgr,'edenCancelScan',11)
scan(targetMgr,'edenCancelScan',11)
assert failed == [11] and not targetMgr.targeting
tasks[:] = []
ran = []
cycle = Box(destroyed=False, ramp_active=False, DoActivateRampsThread=lambda:ran.append(1))
queue = wrapper('DoActivateRamps',None)
idle = wrapper('IdleRamps',lambda button:ran.append(0))
queue(cycle)
idle(cycle)
run()
assert ran == [0] and ('module.ramp.superseded',False) in stages
queue(cycle)
idle(cycle)
queue(cycle)
run()
run()
assert ran == [0,0,1]
cycle.ramp_active = True
queue(cycle)
assert not tasks
cycle.ramp_active = False
queue(cycle)
cycle.destroyed = True
run()
assert ran == [0,0,1]
assert ('wallet.tab.0',True) in stages
class ShipCargo(object):
    pass
for name, owner, stage in [('Load',Box(),'wallet.personal'),('__ChangeViewMode',ShipCargo(),'cargo.view')]:
    assert wrapper(name, lambda x: 42)(owner)==42
    assert stages[-1]==(stage+'.ready',False)
    def fail(x):
        raise KeyError('RecordNotFound', 42)
    try:
        wrapper(name,fail)(owner)
        assert False
    except KeyError as ex:
        assert ex.args==('RecordNotFound',42)
    assert stages[-1]==(stage,True)
open('passed','w').write('PASS')
"""


def test(root, code):
    build = runpy.run_path(str(Path(__file__).with_name('Build-SoloHud.py')))
    with tempfile.TemporaryDirectory() as tmp, zipfile.ZipFile(root/'tq/code.ccp') as src, zipfile.ZipFile(code) as result:
        assert hashlib.sha256((root/'tq/code.ccp').read_bytes()).hexdigest()==build['COMPILER']['PINNED_SHA256']
        assert result.namelist() == src.namelist() + ['eden_solo_hud.pyj']
        changed = [a.filename for a,b in zip(src.infolist(),result.infolist()) if src.read(a)!=result.read(b)]
        assert sorted(changed)==sorted(build['WRAPPERS'])
        work = Path(tmp)
        (work/'hud').write_bytes(zlib.decompress(result.read('eden_solo_hud.pyj')))
        adapters = {}
        for file, (name, wrapper) in list(build['WRAPPERS'].items()) + list(build['EXTRA_WRAPPERS'].items()):
            if not file.endswith('overviewPanel.pyj'):
                adapters[name] = wrapper.replace('        pass\n', '        return action(self, **kwargs)\n'
                                                  if name == 'OnOpenView' else '        return action(self)\n')
        src = 'adapters = ' + repr(adapters) + '\n' + PY27_TEST
        build['COMPILER']['run_compiler'](root, work, src, None)
        assert (work/'passed').read_text()=='PASS'
        print('PASS: %d stock entries compared, %d adapted modules, one HUD module; real Python 2.7 runtime with UI/RPC doubles' %
              (len(result.infolist()) - 1, len(changed)))


if __name__ == '__main__':
    test(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
