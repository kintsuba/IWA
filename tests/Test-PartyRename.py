"""Rename via actual camp controls; verify text cell, event and saved name."""
import argparse,json,subprocess,time,uuid,sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/'CardWirthRE'/'tests'))
from party_rename import fixture,make_inn


def main():
    parser=argparse.ArgumentParser();parser.add_argument('app',type=Path);parser.add_argument('--narrow',action='store_true');args=parser.parse_args()
    run=ROOT/'out'/('party-rename-'+uuid.uuid4().hex[:8]);inns=run/'Inns';inns.mkdir(parents=True);scenario=run/'Scenario';scenario.mkdir();fixture(scenario/'test.wsn','WSN');inn=inns/'test.json';make_inn(inn)
    (run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),'utf8')
    fonts=run/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','button','body','status','input','listItem','listDetail','tab')} if args.narrow else {}),'utf8')
    p=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(ROOT/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',cwd=ROOT)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
    def act(name=None,kind='Button',id=None):
        q={'id':id} if id else dict(name=name,type=kind);req('wait',**q);req('activate',**q);time.sleep(.35)
    def shot(name):
        req('screenshot',path=str(run/(name+'.png')));v=req('state',text=True,bounds=True);(run/(name+'.json')).write_text(json.dumps(v,ensure_ascii=False),'utf8');return v
    def wait_name(name,automation_id='AdventureMessage'):
        for _ in range(40):
            v=req('state',text=True)
            if any(c.get('id')==automation_id and name in c.get('name','') for c in v['controls']):return
            time.sleep(.25)
        raise AssertionError((name,v))
    try:
        assert json.loads(p.stdout.readline())['ready'];print('artifacts',run,flush=True);req('resize',width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
        act('スタート');act('Test inn','ListItem');act('入る');act('貼紙を見る');act('依頼を受ける');act('キャンプ');act('パーティ情報');req('wait',id='AdventurePartyName');shot('initial')
        req('set',id='AdventurePartyName',value='取り消す');shot('cancel-draft');act('キャンプへ戻る');act('テーブル');act('確認');wait_name('名前：勇者一行');act('OK');act('キャンプ');act('パーティ情報');req('set',id='AdventurePartyName',value='ベル');time.sleep(.3);shot('edit');act(id='AdventurePartyNameApply');req('wait',name='パーティ情報',type='Button');act('テーブル');req('wait',name='確認',type='Button');shot('renamed');act('確認');wait_name('名前：ベル／ベル');shot('dialogue');act('OK');act('終了');time.sleep(.8);req('wait',name='貼紙を見る',type='Button');assert json.loads(inn.read_text('utf8'))['party']['name']=='ベル';print('party name UI, dialog and return save passed',flush=True)
    except Exception:
        try:shot('failure')
        except Exception:pass
        raise
    finally:
        assert req('force-quit')['exited'];p.stdin.close();p.wait(timeout=15)
if __name__=='__main__':main()
