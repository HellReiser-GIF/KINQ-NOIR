import { createRoot } from 'react-dom/client';
import { useState } from 'react';
import { KinqUpdate } from './src/pages/KinqUpdate';
import { Dialog, type DialogSpec } from './src/ui/Dialog';
import { WorkspaceContext, type Workspace } from './src/workspace';
import './src/styles/theme.css';
import './src/styles/controls.css';
import './src/styles/layout.css';
import './src/styles/pages.css';
import './src/styles/reports.css';
import './src/styles/kinq.css';

declare global { interface Window { qaCalls: string[]; qaNotifications:string[]; } }
window.qaCalls=[]; window.qaNotifications=[];
let events: unknown = new URLSearchParams(location.search).has('corrupt')
  ? ['UPDATE_CURRENT','https://private.invalid/SECRET_FIXTURE'] : ['CHECK_FAILED','UPDATE_CURRENT','UPDATE_CURRENT'];
const invoke=async (request: {operation:string;payload?:{confirmed?:boolean}})=>{
  window.qaCalls.push(request.operation);
  if (request.operation==='kinqActionHistoryGet') return structuredClone(events);
  if (request.operation==='kinqActionHistoryClear' && request.payload?.confirmed===true) {
    events=[]; return {cleared:true};
  }
  throw new Error('No external operations allowed in fixture');
};
function Fixture(){
 const [dialog,setDialog]=useState<DialogSpec|null>(null);
 const workspace={state:{components:{manager:{installed:'1.3.8 PREVIEW'}},operation:null},preview:false,invoke,dialog:setDialog,notify:(message:string)=>window.qaNotifications.push(message)} as unknown as Workspace;
 return <WorkspaceContext.Provider value={workspace}><main style={{height:'100%',overflow:'auto',padding:16}}><KinqUpdate/></main>
 {dialog && <Dialog spec={dialog} onClose={()=>setDialog(null)} />}</WorkspaceContext.Provider>;
}
createRoot(document.getElementById('root')!).render(<Fixture/>);
