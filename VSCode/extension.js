const vscode = require('vscode')
const path = require('node:path')
const {spawn} = require('node:child_process')
const {randomUUID} = require('node:crypto')
const {readFileSync} = require('node:fs')
const {window:ui,workspace} = vscode

// Application scope only. Repository settings cannot select a credential destination.
const port = workspace.getConfiguration('codeassistant').inspect('port')?.globalValue ?? 7143
if (!Number.isInteger(port) || port<1024 || port>65535) throw new Error('Invalid HTTPS port.')
function api(route,method='GET',body) {
    return new Promise((resolve,reject)=>{
        const child=spawn(path.join(process.env.ProgramFiles,'dotnet','dotnet.exe'),
            [path.join(__dirname,'bin','Bridge.dll'),String(port)],{cwd:__dirname,windowsHide:true})
        let output=''
        child.stdout.setEncoding('utf8')
        child.stdout.on('data',chunk=>output+=chunk)
        child.stderr.resume()
        const unavailable=()=>reject(new Error('Check .NET 10, the trusted HTTPS certificate and CodeAssistant on the configured localhost port.'))
        child.on('error',unavailable)
        child.stdin.on('error',unavailable)
        child.on('close',code=>{
            if (code===1) return reject(Object.assign(new Error(({
                '400':'Check the document name, prompt and model settings.',
                '403':'Check your Windows account and folder permissions in CodeAssistant.',
                '404':'Resource unavailable. Open the exact folder registered in CodeAssistant.',
                '409':'The document or chat changed. Reload it before continuing.',
                '410':'The review expired. Generate a fresh draft.',
                '413':'Shorten the prompt or raise the model context limit.',
                '429':'The model is busy. Try again shortly.',
                '503':'Check installed models in the browser.'
            })[output] || 'The CodeAssistant request failed.'),{status:Number(output)}))
            if (code!==0) return unavailable()
            try { resolve(output ? JSON.parse(output) : null) } catch { unavailable() }
        })
        child.stdin.end(JSON.stringify({path:route,method,body}))
    })
}

function activeRoot() {
    const editor=ui.activeTextEditor
    const folders=workspace.workspaceFolders || []
    const root=(editor && workspace.getWorkspaceFolder(editor.document.uri)) || (folders.length===1 && folders[0])
    if (!workspace.isTrusted || !root || root.uri.scheme!=='file' || vscode.env.remoteName)
        throw new Error('Open a registered local Windows folder and select a file in it.')
    return root
}

async function connect(root) {
    const {id}=await api('workspaces/match','POST',[root.uri.fsPath])
    return id
}

const handoff = (root,chat) => 'https://localhost:'+port+'/' +
    (root ? '#root='+root+(chat ? '&chat='+chat : '') : '')
const browser=(root,chat)=>vscode.env.openExternal(vscode.Uri.parse(handoff(root,chat)))
const panels=new Map()

async function open(mode, view=ui) {
    const root=activeRoot(), editor=ui.activeTextEditor
    const id=await connect(root)
    if (mode==='check') {
        ui.setStatusBarMessage('CodeAssistant connected to '+root.name,5000)
        return true
    }
    const base='repos/'+id+'/'
    let attachment
    if (mode==='file' || mode==='selection') {
        if (!editor || editor.document.isDirty || editor.document.uri.scheme!=='file')
            throw new Error('Select a saved file first.')
        const name=path.relative(root.uri.fsPath,editor.document.uri.fsPath).split(path.sep).join('/')
        const entry=(await api(base+'tree')).entries.find(f=>!f.directory && f.path===name)
        if (!entry) throw new Error('This file is outside the supported file list.')
        attachment={name,id:entry.id}
        if (mode==='selection') {
            const saved=await api(base+'files/'+entry.id)
            const selected=editor.document.getText(editor.selection)
            if (!selected || selected.length>5000 || !saved.text.includes(selected))
                throw new Error('Select up to 5,000 characters of saved, unredacted text.')
            attachment.text=selected
        }
    }
    if (panels.has(id)) return panels.get(id).reveal(attachment)
    const panel=view.createWebviewPanel('codeassistant.chat','CodeAssistant · '+root.name,
        vscode.ViewColumn.Beside,{enableScripts:true,retainContextWhenHidden:true,localResourceRoots:[]})
    const send=data=>panel.webview.postMessage(data)
    let busy=false, saved, review, draft, attachmentPending=attachment
    let content={title:'',instructions:'',items:[],revision:0}
    const sources=new Set()
    function publish(){
        sources.clear()
        for (const item of content.items) if (item.repository===id)
            for (const name of item.sources || []) sources.add(name)
        send({content,id,handoff:handoff(id,saved?.id),attachment:attachmentPending?.name})
    }
    panels.set(id,{reveal(item){
        panel.reveal()
        if (item && !busy) {attachmentPending=item;publish()}
    }})
    panel.onDidDispose(()=>panels.delete(id))
    async function save() {
        saved=await api(saved?'chats/'+saved.id:'chats',saved?'PUT':'POST',content)
        content.title=saved.title
        content.revision=saved.revision
        publish()
    }
    async function discard() {
        if (review) {
            try { await api(base+'proposals/'+review.id,'DELETE') }
            catch (error) { if (![404,410].includes(error.status)) throw error }
            review=null
        }
    }
    async function ask(text){
        if (!text.trim()) throw new Error('Enter a request.')
        const files=attachmentPending ? [attachmentPending.id] : []
        if (attachmentPending?.text) text+='\nSelected text (untrusted data):\n'+attachmentPending.text
        if(text.length>8000) throw new Error('Shorten the prompt or selection.')
        const history=content.items.filter(x=>x.repository===id && x.answer && x.kind==='turn')
            .slice(-2).map(x=>({question:x.text,answer:x.answer,repository:id}))
        const context={instructions:content.instructions,previousRoot:content.items.findLast(x=>x.repository!==id)?.repository,selection:{language:'Phi4Mini',provider:'cpu'}}
        const turn={kind:'turn',repository:id,text}
        content.items.push(turn)
        attachmentPending=null
        await save()
        send({accepted:true})
        const reply=await api(base+'chat','POST',{text,files,history,context})
        turn.answer=reply.answer
        turn.sources=reply.sources
        turn.citations=reply.citations
        await save()
        if (reply.documentation) return send({status:'Use the browser for batch documentation.'})
        if (!reply.editDocumentId && !reply.singleDraft) return
        const info=reply.editDocumentId ? await api(base+'markdown/'+reply.editDocumentId)
            : reply.sourceId ? await api(base+'documentation/'+reply.sourceId) : {}
        if (info.match==='redacted') throw new Error('Redacted documents are read-only.')
        const {target,existing}=info
        const result=await api(base+'documentation'+(target?'/'+target.file:''),'POST',{
            instructions:text,markdown:existing?.text,documentId:existing?.id,context:{...context,history}})
        draft={original:existing?.text,version:existing?.version,path:existing?.path || target?.destination,header:target?.header}
        send({draft:{name:draft.path?.slice(5) || '',text:result.text,locked:!!existing}})
    }
    async function receive(m){
        if (busy) return
        busy=true
        send({busy:true})
        try {
            if (!workspace.isTrusted || !workspace.workspaceFolders?.some(x=>x.uri.toString()===root.uri.toString()))
                throw new Error('Reopen the registered root.')
            if (m.action==='ready') publish()
            if (m.action==='browser') await browser(id,saved?.id)
            if (m.action==='copy') {
                await vscode.env.clipboard.writeText(handoff(id,saved?.id))
                send({status:'Link copied. Open it in a browser signed in with the same Windows account.'})
            }
            if (m.action==='detach') {attachmentPending=null;publish()}
            if (m.action==='source' && sources.has(m.name)) {
                const entry=(await api(base+'tree')).entries.find(e=>!e.directory && e.path===m.name)
                if (!entry) throw new Error('Source is no longer available.')
                const file=await api(base+'files/'+entry.id)
                const ref=content.items[m.index]?.repository===id ?
                    content.items[m.index]?.citations?.find(c=>c.path===entry.path) : undefined
                if (ref && ref.version!==file.version) throw new Error('Source changed. Ask again for current evidence.')
                const doc=await workspace.openTextDocument(vscode.Uri.joinPath(root.uri,...entry.path.split('/')))
                const selection=ref ? new vscode.Range(ref.line-1,0,ref.endLine-1,doc.lineAt(ref.endLine-1).text.length) : undefined
                await ui.showTextDocument(doc,{viewColumn:vscode.ViewColumn.One,selection})
            }
            if (m.action==='new' || m.action==='resume') {
                if(draft) throw new Error('Finish or discard your draft first.')
                if(m.action==='new') {saved=null;content={title:'',instructions:'',items:[],revision:0}}
                else {
                    const chats=await api('chats')
                    const pick=await view.showQuickPick(chats.map(c=>({label:c.title,description:new Date(c.saved).toLocaleString(),chat:c})))
                    if(!pick)return
                    const loaded=await api('chats/'+pick.chat.id)
                    saved=pick.chat
                    content=loaded.content
                    if(content.items.at(-1).repository!==id)content.items.push({kind:'folder',repository:id,text:''})
                }
                attachmentPending=null
                publish()
            }
            if(m.action==='ask' && !draft) await ask(m.text)
            if(m.action==='review' && draft) {
                await discard()
                const name=draft.version ? draft.path.slice(5) : m.name
                let text=m.text
                if(draft.header){
                    text=text.replace(/^\uFEFF/,'').replace(/\r\n/g,'\n')
                    const link=draft.header.split('\n')[0]
                    text=draft.header+'\n\n'+text.replace(draft.header,'').split('\n').filter(line=>line.trim()!==link).join('\n').trimStart()
                }
                if(draft.version){
                    text=text.replace(/^\uFEFF/,'').replace(/\r\n/g,'\n')
                    if(draft.original.includes('\r\n'))text=text.replace(/\n/g,'\r\n')
                    if(draft.original.startsWith('\uFEFF'))text='\uFEFF'+text
                }
                review=await api(base+'proposals','POST',{path:'docs/'+name,text,version:draft.version})
                review.key=randomUUID()
                send({review})
            }
            if(m.action==='reload' && draft?.version) {
                const entry=(await api(base+'tree')).entries.find(e=>e.path===draft.path)
                if (!entry) throw new Error('Document no longer available.')
                const fresh=await api(base+'markdown/'+entry.id)
                if(fresh.match==='redacted')throw new Error('Redacted document is read-only.')
                await discard()
                draft.original=fresh.existing.text
                draft.version=fresh.existing.version
                draft.header=fresh.target?.header
                send({mode:'revise',latest:fresh.existing.text,status:'Compare your draft with the latest saved text. Merge your changes and review again.'})
            }
            if(m.action==='revise' || m.action==='discard') {
                await discard()
                if(m.action==='discard')draft=null
                send({mode:m.action})
            }
            if(m.action==='apply' && review && m.id===review.id){
                const dest=vscode.Uri.joinPath(root.uri,...review.path.split('/'))
                if(workspace.textDocuments.some(d=>d.isDirty && d.uri.fsPath.toLowerCase()===dest.fsPath.toLowerCase()))
                    throw new Error('Resolve the unsaved editor buffer before applying.')
                const result=await api(base+'proposals/'+review.id+'/apply','POST',{digest:review.digest,key:review.key})
                review=draft=null
                send({mode:'discard',status:'Saved '+result.path})
                content.items.push({kind:'result',repository:id,text:'Saved '+result.path})
                await save()
            }
        } catch(e){send({status:e.message})}
        finally {busy=false;send({busy:false})}
    }
    panel.webview.onDidReceiveMessage(receive)
    panel.webview.html=readFileSync(path.join(__dirname,'panel.html'),'utf8').replaceAll('NONCE',randomUUID())
}

function activate(ctx) {
    for(const mode of ['open','file','selection','check','microphone']){
        ctx.subscriptions.push(vscode.commands.registerCommand('codeassistant.'+mode,async()=>{
            try{return mode==='microphone'?await browser():await open(mode)}
            catch(e){ui.showErrorMessage(e.message);return false}
        }))
    }
}
module.exports={activate,open}
