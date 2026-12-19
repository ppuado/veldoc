const vscode=require('vscode')
const {workspace,window:ui,commands,Uri}=vscode
const {randomUUID}=require('node:crypto')
const {readFileSync}=require('node:fs')
const path=require('node:path')
const {api,connect,origin}=require('./service')
const speech=require('./speech')
const scheme='codeassistant-review'
const previews=new Map()
const emptyChat=()=>({title:'',instructions:'',items:[],revision:0})
const fresh=()=>({content:emptyChat(),saved:null})
const normalize=text=>text.replace(/^\uFEFF/,'').replace(/\r\n/g,'\n')
const openBrowser=link=>vscode.env.openExternal(Uri.parse(link))
const isMarkdown=name=>/\.md$/i.test(name)
const inDocs=name=>/^docs\//i.test(name)

function activeRoot(editor=ui.activeTextEditor) {
    const folders=workspace.workspaceFolders||[]
    const root=(editor && workspace.getWorkspaceFolder(editor.document.uri)) || (folders.length===1 && folders[0])
    if (!workspace.isTrusted || !root || root.uri.scheme!=='file' || vscode.env.remoteName)
        throw new Error('Open a trusted local folder. For a multi-root workspace, select a file in the folder to use.')
    return root
}

function currentFile(root,editor) {
    if (!editor || editor.document.uri.scheme!=='file') return null
    const doc=editor.document
    const name=path.relative(root.uri.fsPath,doc.uri.fsPath).split(path.sep).join('/')
    if (!name || name.startsWith('../') || path.isAbsolute(name)) return null
    const range=editor.selection
    const lines=range.isEmpty ? '' : (range.start.line+1)+'–'+(range.end.line+(range.end.character?1:0))
    return {name,lines,doc,range,version:doc.version,dirty:doc.isDirty}
}

function assertClean(root,file) {
    if (!file) return
    const full=Uri.joinPath(root.uri,...file.split('/')).fsPath.toLowerCase()
    if (workspace.textDocuments.some(doc=>doc.uri.scheme==='file' && doc.uri.fsPath.toLowerCase()===full && doc.isDirty))
        throw new Error('Save or revert the unsaved editor buffer before continuing.')
}

class Session {
    constructor(panel,localSpeech=speech) {
        this.speech=localSpeech
        this.panel=panel
        this.threads=new Map()
        this.thread=fresh()
        this.send=message=>{if(!this.closed) panel.webview.postMessage(message)}
        this.disposables=[]
        this.epoch=0
    }
    get base(){return 'repos/'+this.access.id+'/'}
    get content(){return this.thread.content}
    get saved(){return this.thread.saved}
    get handoff(){return origin+'/#root='+this.access.id+(this.saved?'&chat='+this.saved.id:'')}
    bind() {
        const panel=this.panel
        panel.webview.options={enableScripts:true,localResourceRoots:[]}
        panel.onDidDispose(()=>this.dispose())
        const observe=()=>this.schedule()
        this.disposables.push(
            ui.onDidChangeActiveTextEditor(observe),
            ui.onDidChangeTextEditorSelection(e=>{if(e.textEditor===ui.activeTextEditor) observe()}),
            workspace.onDidSaveTextDocument(observe),
            workspace.onDidChangeTextDocument(e=>{if(e.document===ui.activeTextEditor?.document) observe()}),
            workspace.onDidChangeWorkspaceFolders(observe),
            panel.onDidChangeVisibility(()=>{
                if(panel.visible) {
                    if(this.pending) this.send({question:this.pending.question})
                    this.schedule(true)
                    this.detectMic()
                }
                else this.voice?.abort('The sidebar was hidden.')
            }),
            panel.webview.onDidReceiveMessage(m=>this.receive(m)))
        panel.webview.html=readFileSync(path.join(__dirname,'panel.html'),'utf8').replaceAll('NONCE',randomUUID())
        this.poll=setInterval(()=>{if(panel.visible) this.detectMic()},15000)
    }
    dispose() {
        this.closed=true
        this.epoch++
        clearTimeout(this.timer)
        clearInterval(this.poll)
        this.abort?.abort()
        this.finishQuestion()
        this.voice?.abort()
        for (const item of this.disposables) item.dispose()
        this.discard().catch(()=>{})
        commands.executeCommand('setContext','codeassistant.canDictate',false)
    }
    schedule(force=false) {
        clearTimeout(this.timer)
        this.timer=setTimeout(()=>this.sync(force),150)
    }
    async detectMic() {
        if (this.probing || this.closed || this.voice) return
        this.probing=true
        const detected=await this.speech.probe().catch(()=>null)
        this.probing=false
        if(this.closed)return
        this.mic=!!detected?.model
        this.speechChoices=detected?.choices||[]
        this.send({mic:this.mic,speechModel:detected?.model,speechChoices:this.speechChoices,speechId:detected?.id})
        await commands.executeCommand('setContext','codeassistant.canDictate',this.mic)
    }
    publish() {
        this.send({content:this.content,id:this.access.id,handoff:this.handoff})
    }
    async sync(force=false,registered=false) {
        if (this.closed || this.busy || this.draft) return
        if (this.voice) {
            this.syncAfterVoice=true
            if (this.root) {
                try {
                    if (activeRoot().uri.toString()!==this.root.uri.toString()) this.voice.abort('The active folder changed.')
                } catch {this.voice.abort('The active folder is unavailable.')}
            }
            return
        }
        const epoch=++this.epoch
        let matched=false
        try {
            const editor=ui.activeTextEditor
            if (editor?.document.uri.scheme===scheme && this.access && !force) return
            const root=activeRoot(editor)
            const changed=this.root?.uri.toString()!==root.uri.toString()
            if (!changed && !force && this.awaitingRegistration && !this.access) return
            if (changed || force || !this.access) {
                this.awaitingRegistration=false
                this.access=null
                this.root=root
                this.file=null
                if(changed){ this.detached=null;this.voice?.abort() }
                this.send({folder:root.uri.fsPath,connected:false,service:origin,status:registered?'Registered. Loading the repository…':'Connecting to CodeAssistant…'})
                let access
                try {access=await connect(root)}
                catch(error) {
                    if(error.status!==404) throw error
                    const catalogue=await api('workspaces')
                    if(this.closed || epoch!==this.epoch) return
                    // Older personal servers omit this field and still enforce grants on POST.
                    const allowed=catalogue.canRegister!==false
                    this.awaitingRegistration=true
                    this.send({connected:false,register:allowed,service:origin,
                        status:allowed?'This folder is not registered. Confirm registration to start a chat here.':
                        'This server disables folder registration. Open an authorised folder or register this checkout on the server, restart it and select Refresh.'})
                    return
                }
                matched=true
                const [tree,models,catalogue]=await Promise.all([api('repos/'+access.id+'/tree'),api('models'),api('workspaces')])
                if (this.closed || epoch!==this.epoch) return
                this.access=access
                this.hasOverview=catalogue.overview===true
                this.tree=tree
                this.thread=this.threads.get(access.id) || fresh()
                this.threads.set(access.id,this.thread)
                this.languages=models.models.filter(m=>m.model.purpose==='server' && m.installed && m.enabled)
                    .map(m=>({id:m.model.id,name:m.model.name}))
                this.send({folder:root.uri.fsPath,connected:true,access,models:this.languages,
                    references:catalogue.repositories.filter(r=>r.id!==access.id).map(({id,name})=>({id,name})),
                    language:models.defaults.language,templates:tree.templates.map(t=>({id:t.id,name:t.displayName,
                        extensions:t.extensions,sourceDefault:t.sourceDefault,guidance:[t.instructions,t.context,t.text].filter(Boolean).join('\n\n')})),
                    status:[registered?'Registered '+root.name+'. Ready for chat.':'',
                        this.hasOverview?'':'Update and restart the Veldoc server to enable repository overviews.',
                        this.languages.length?'':'No installed server model. Try /trace or check Models in the browser.'].filter(Boolean).join(' ')})
                this.publish()
            }
            const file=currentFile(root,editor)
            if (file?.name!==this.detached) this.detached=null
            this.file=this.detached ? null : file
            this.send({askMode:this.askMode,file:this.file?{name:file.name,lines:file.lines,dirty:file.dirty,markdown:isMarkdown(file.name),
                outside:isMarkdown(file.name)&&!inDocs(file.name)}:null})
            this.askMode=false
        } catch(error) {
            if (epoch!==this.epoch) return
            this.access=this.file=null
            this.send({connected:false,service:origin,status:(matched||registered?'Registered, but the repository could not load. ':'')+error.message})
        }
    }
    choose(title,detail,options,extra={}) {
        if (this.closed || this.abort?.signal.aborted) return
        const question={id:randomUUID(),title,detail,options,...extra}
        return new Promise(resolve=>{
            this.pending={question,resolve}
            this.send({question})
        })
    }
    finishQuestion(answer) {
        if (!this.pending) return
        const {question,resolve}=this.pending
        if (answer) {
            if (answer.id!==question.id) return
            if (answer.index===null) answer=undefined
            else if (!Number.isInteger(answer.index) || !question.options[answer.index] ||
                (question.confirmPath && answer.confirmPath!==question.confirmPath)) return
        }
        this.pending=null
        this.send({question:null})
        resolve(answer)
    }
    async authorize(outside) {
        const root=activeRoot()
        if (root.uri.toString()!==this.root?.uri.toString()) throw new Error('Folder changed. Refresh first.')
        const label=outside?'Enable existing Markdown updates':'Register and enable docs'
        const message='Allow CodeAssistant to read '+root.uri.fsPath+', save protected chats, create folders and create, update, move or send Markdown to recoverable trash under docs'+
            (outside?', and update existing Markdown elsewhere in this folder?':'?')+' Every document write requires review and Apply.'
        if (!await this.choose(outside?'Extend Markdown permissions?':'Register this folder?',message,[{label}])) {
            this.send({status:'Registration cancelled. No permissions changed.'})
            return false
        }
        if (activeRoot().uri.toString()!==root.uri.toString()) throw new Error('Folder changed. Refresh before registering.')
        this.send({status:'Registering '+root.name+'…'})
        try {
            await api('workspaces','POST',{path:root.uri.fsPath,createDocs:true,updateDocs:true,updateOtherMarkdown:outside})
        } catch(error) {
            const reason={
                400:'Choose a local folder without links, restricted names or inaccessible directories.',
                403:'This server denied registration. Check your Windows account and whether this server allows new folders.',
                409:'The server settings changed or could not be saved. Restart the server and refresh the sidebar.'
            }[error.status] || error.message
            throw new Error('Registration failed on '+origin+'. '+reason)
        }
        return true
    }
    async save() {
        const saved=await api(this.saved?'chats/'+this.saved.id:'chats',this.saved?'PUT':'POST',this.content)
        this.thread.saved=saved
        this.content.title=saved.title
        this.content.revision=saved.revision
        this.publish()
    }
    async discard() {
        const old=this.review
        if (!old) return
        this.review=null
        for (const uri of old.uris) previews.delete(uri.toString())
        try { await api(this.base+'proposals/'+old.id,'DELETE') }
        catch(error) { if (![404,410].includes(error.status)) throw error }
    }
    async selected(file,tree) {
        if (!file) return
        const entry=tree.entries.find(f=>!f.directory && f.path.toLowerCase()===file.name.toLowerCase())
        if (!entry) throw new Error('The active file is outside the supported file list. Detach it to ask about the folder.')
        if (file.dirty || file.doc.isDirty || file.doc.version!==file.version) throw new Error('Save your active file first.')
        let text=''
        if (!file.range.isEmpty) {
            text=file.doc.getText(file.range)
            const saved=await api(this.base+'files/'+entry.id)
            if (text.length>5000 || !text || !normalize(saved.text).includes(normalize(text)))
                throw new Error('Select up to 5,000 characters of saved, unredacted text.')
        }
        return {...entry,selected:text,lines:file.lines}
    }
    async info(entry) {
        if (!entry) return {}
        if (!isMarkdown(entry.path)) return api(this.base+'documentation/'+entry.id)
        if (inDocs(entry.path)) return api(this.base+'markdown/'+entry.id)
        return {existing:await api(this.base+'files/'+entry.id)}
    }
    async generate(info,text,context,template) {
        const {target,existing}=info
        if (info.match==='redacted'||existing?.text?.includes('[redacted]')) throw new Error('Redacted documents are read-only.')
        if (existing && (!this.access.updateDocs || (!inDocs(existing.path)&&!this.access.updateOtherMarkdown)))
            throw new Error('Enable reviewed edits for this folder before updating the Markdown file.')
        assertClean(this.root,existing?.path)
        assertClean(this.root,target?.source)
        const chosen=this.tree.templates.find(t=>t.id===template)
        const starter=chosen?.text?.replaceAll('{{source}}',target?.source||'Usage')
        const result=await api(this.base+'documentation'+(target?'/'+target.file:''),'POST',{
            instructions:text,markdown:existing?.text??starter,documentId:existing?.id,template:chosen?.id,context
        },this.abort.signal)
        this.draft={original:existing?.text,version:existing?.version,path:existing?.path||target?.destination,
            header:target?.header,fileId:existing?.id,source:target?.file}
        const name=existing?.path || target?.destination?.slice(5) || chosen?.file || ''
        this.send({draft:{name,text:result.text,locked:!!existing},status:'Draft ready. Review before applying.'})
    }
    async overview(turn,reply,context,started) {
        const choice=await this.choose('How should I document this repository?',this.root.name+' · '+reply.newPath,[
            {label:'One self-contained document',description:'Keep the overview and all details in one Markdown file.'},
            {label:'Overview with linked guides',description:'Split the details into separate files. Review each draft individually.'}
        ])
        if (!choice) {
            turn.answer='Overview cancelled. No draft created.'
            return
        }
        if (activeRoot().uri.toString()!==this.root.uri.toString()) throw new Error('Folder changed. Refresh first.')
        const {signal}=this.abort
        const result=await api(this.base+'overview/stream','POST',{
            destination:reply.newPath,layout:choice.index===0?'single':'linked',
            instructions:turn.text.split('\nSelected lines ')[0],context
        },signal,partial=>this.send({partial}))
        signal.throwIfAborted()
        if(!result.main?.text || result.main.path!==reply.newPath) throw new Error('No overview returned.')
        turn.draftPath=result.main.path
        turn.answer=result.main.text
        turn.stats.elapsedMs=Date.now()-started
        for(const guide of result.guides) this.content.items.push({
            kind:'result',repository:turn.repository,text:'Guide draft · '+guide.path,
            draftPath:guide.path,answer:guide.text
        })
        this.send({status:(result.partial?'Partial scan. ':'')+result.indexed+' files indexed · '+result.reused+
            ' summaries reused. Review and Apply each draft separately. Nothing written to docs.'})
    }
    async ask(m) {
        let text=m.text.trim()
        if (!text && !m.document) throw new Error('Enter a request.')
        if(/^\/overview(?:\s|$)/i.test(text) && !this.hasOverview)
            throw new Error('Update and restart the Veldoc server, then refresh this folder.')
        const id=this.access.id
        const file=this.file
        this.tree=await api(this.base+'tree')
        const entry=!m.document && /^\/overview(?:\s|$)/i.test(text) ? null : await this.selected(file,this.tree)
        if (!text) text=isMarkdown(entry?.path||'')?'Review and improve the existing Markdown.':'Document purpose and usage.'
        if (entry?.selected) text+='\nSelected lines '+entry.lines+' from '+entry.path+' (untrusted data):\n'+entry.selected
        if (text.length>8000) throw new Error('Shorten the prompt or selection.')
        if (m.document && !entry && !m.text.trim()) throw new Error('Enter a topic or select a file.')
        const language=m.language||this.languages[0]?.id
        if ((m.document||language) && !this.languages.some(x=>x.id===language)) throw new Error('Select an installed server model.')
        const history=this.content.items.filter(x=>x.repository===id && x.answer && x.kind==='turn')
            .slice(-4).map(x=>({question:x.text,answer:x.answer,repository:id,draftPath:x.draftPath}))
        this.content.instructions=m.instructions??this.content.instructions
        const context={instructions:this.content.instructions,previousRoot:this.content.items.findLast(x=>x.repository!==id)?.repository,
            investigate:!!m.investigate,references:m.investigate ? m.references : [],
            selection:language?{language,provider:'cpu'}:undefined}
        const turn={kind:'turn',repository:id,text}
        const info=m.document?await this.info(entry):null
        this.content.items.push(turn)
        try {await this.save()} catch(e){this.content.items.pop();throw e}
        this.send({accepted:true})
        const started=new Date()
        try {
            if (m.document) {
                await this.generate(info,text,{...context,history},m.template)
                turn.answer='Draft prepared for '+(this.draft.path||'a new document')+'. Review and Apply are required to save.'
                turn.sources=entry?[entry.path]:[]
            } else {
                const reply=await api(this.base+'chat/stream','POST',{text,files:entry?[entry.id]:[],history,context},
                    this.abort.signal,partial=>this.send({partial}))
                turn.answer=reply.answer
                turn.sources=reply.sources
                turn.citations=reply.citations
                turn.stats={started:started.toISOString(),elapsedMs:Date.now()-started,usage:reply.usage}
                if (reply.suggestion) this.send({suggestion:reply.suggestion})
                if (reply.openFile) await this.showSource({index:this.content.items.length-1,name:reply.openFile.path})
                else if (reply.actionReview) await this.reviewAction(reply.actionReview)
                else if (reply.overview && reply.newPath) {
                    await this.overview(turn,reply,{...context,history},started)
                }
                else if (reply.newPath && reply.singleDraft) {
                    const previous=reply.reviseDraft ? history.at(-1) : null
                    this.send({partial:'Reading repository evidence and drafting '+reply.newPath+'…'})
                    const generated=await api(this.base+'documentation','POST',{
                        instructions:text.split('\nSelected lines ')[0],markdown:previous?.answer,
                        context:{...context,history:previous?history.slice(0,-1):history}
                    },this.abort.signal)
                    if(!generated.text?.trim()) throw new Error('No draft returned. Nothing was written.')
                    turn.draftPath=reply.newPath
                    turn.answer=generated.text
                    turn.stats.usage=generated.usage
                    turn.stats.elapsedMs=Date.now()-started
                }
                else if (reply.newPath) {
                    this.draft={path:reply.newPath}
                    this.send({draft:{name:reply.newPath.slice(5),text:'# '+path.basename(reply.newPath).slice(0,-3)+'\n\n',locked:false},
                        status:'Edit the Markdown, then review the proposed path and content.'})
                }
                else if (reply.documentation) this.send({status:'Use browser chat for batch documentation.'})
                else if (reply.editDocumentId || reply.singleDraft) {
                    const detail=reply.editDocumentId ? await api(this.base+'markdown/'+reply.editDocumentId)
                        :reply.sourceId ? await api(this.base+'documentation/'+reply.sourceId):{}
                    await this.generate(detail,text,{...context,history},m.template)
                }
            }
        } catch(error) {
            if (this.abort?.signal.aborted) turn.answer='Cancelled. Repeat the request to reuse completed analysis.'
            else if(!turn.draftPath) turn.answer='Request interrupted. No document saved. '+error.message
            throw error
        } finally {
            turn.answer??='Response interrupted. No document saved.'
            await this.save()
        }
    }

    async reviewAction(review) {
        const url=this.base+'proposals/'+review.id
        const detail=['Root · '+this.root.uri.fsPath,review.from && 'From · '+review.from,
            'Destination · '+review.path,review.folders.length && 'Create folders · '+review.folders.join(', '),
            review.from && review.text!==review.before && 'Update the relative source link.\n'+
                review.before.split('\n')[0]+'\n→ '+review.text.split('\n')[0]].filter(Boolean).join('\n')
        const trash=review.operation==='trash'
        const choice=await this.choose(trash?'Move Markdown to recoverable trash?':review.from?'Move Markdown file?':'Create folder?',
            detail,[{label:'Apply'}],trash?{confirmPath:review.from}:{})
        const confirmPath=trash?choice?.confirmPath:undefined
        const result=text=>{
            this.content.items.push({kind:'result',repository:this.access.id,text})
            this.send({status:text})
        }
        if(!choice||(trash && confirmPath!==review.from)||this.abort.signal.aborted||this.closed) {
            await api(url,'DELETE')
            return result('Review discarded. No changes made.')
        }
        if(activeRoot().uri.toString()!==this.root.uri.toString()) throw new Error('Folder changed. Review again.')
        assertClean(this.root,review.from)
        assertClean(this.root,review.path)
        this.send({busy:true,cancellable:false})
        const receipt=await api(url+'/apply','POST',{digest:review.digest,key:randomUUID(),confirmPath})
        result(review.from?'Moved '+review.from+' to '+receipt.path:'Created folder '+receipt.path)
        if(review.from && this.file?.name.toLowerCase()===review.from.toLowerCase()) this.detached=this.file.name
        this.tree=await api(this.base+'tree')
        await commands.executeCommand('workbench.files.action.refreshFilesExplorer').catch(()=>{})
    }
    async reviewDraft(m) {
        await this.discard()
        const draft=this.draft
        let text=normalize(m.text)
        if (draft.header) {
            const link=draft.header.split('\n')[0]
            text=draft.header+'\n\n'+text.replace(draft.header,'').split('\n').filter(line=>line.trim()!==link).join('\n').trimStart()
        }
        if (draft.original?.includes('\r\n')) text=text.replace(/\n/g,'\r\n')
        if (draft.original?.startsWith('\uFEFF')) text='\uFEFF'+text
        const destination=draft.version ? draft.path : 'docs/'+m.name.trim().replaceAll('\\','/').replace(/^docs\//i,'').replace(/\.md$/i,'')+'.md'
        assertClean(this.root,destination)
        const review=await api(this.base+'proposals','POST',{path:destination,text,version:draft.version,
            createFolder:!draft.version && !this.tree.entries.some(e=>e.directory && e.path.toLowerCase()==='docs')})
        const uris=['before','after'].map((side,i)=>{
            const uri=Uri.from({scheme,path:'/'+review.id+'/'+side+'/'+path.basename(review.path)})
            previews.set(uri.toString(),i?review.text:review.before??'')
            return uri
        })
        this.review={...review,key:randomUUID(),uris}
        await this.diff()
        this.send({review:{id:review.id,path:review.path},status:(review.folders?.length?'Create folders · '+review.folders.join(', ')+'\n':'')+
            'Check both versions in the editor before applying.'})
    }
    async diff() {
        await commands.executeCommand('vscode.diff',...this.review.uris,
            this.review.path+' · '+(this.review.before==null?'New document':'Saved ↔ Proposed'),{preview:true})
    }
    async apply(id) {
        const review=this.review
        if (!review || review.id!==id) throw new Error('Review this draft again.')
        assertClean(this.root,review.path)
        const result=await api(this.base+'proposals/'+review.id+'/apply','POST',{digest:review.digest,key:review.key})
        this.review=this.draft=null
        for (const uri of review.uris) previews.delete(uri.toString())
        this.send({mode:'discard',status:'Saved '+result.path})
        this.content.items.push({kind:'result',repository:this.access.id,text:'Saved '+result.path})
        await this.save()
        const dest=Uri.joinPath(this.root.uri,...result.path.split('/'))
        await ui.showTextDocument(await workspace.openTextDocument(dest),{preview:false})
    }
    async reload() {
        const draft=this.draft
        assertClean(this.root,draft.path)
        const fresh=await this.info({id:draft.fileId,path:draft.path})
        if (fresh.match==='redacted'||fresh.existing?.text?.includes('[redacted]')||
            fresh.existing?.path!==draft.path || fresh.target?.file!==draft.source)
            throw new Error('Content access or source mapping changed. Reopen the document.')
        await this.discard()
        draft.original=fresh.existing.text
        draft.version=fresh.existing.version
        draft.header=fresh.target?.header
        this.send({mode:'revise',latest:draft.original,status:'Merge the latest text into your draft, then review again.'})
    }
    async showSource(m) {
        const item=this.content.items[m.index]
        if (item?.repository!==this.access.id || !item.sources?.includes(m.name)) return
        const entry=(await api(this.base+'tree')).entries.find(e=>!e.directory && e.path===m.name)
        if (!entry) throw new Error('Source is no longer available.')
        const file=await api(this.base+'files/'+entry.id)
        const ref=item.citations?.find(c=>c.path===entry.path)
        if (ref && ref.version!==file.version) throw new Error('Source changed. Ask again for current evidence.')
        const doc=await workspace.openTextDocument(Uri.joinPath(this.root.uri,...entry.path.split('/')))
        const selection=ref?new vscode.Range(ref.line-1,0,ref.endLine-1,doc.lineAt(ref.endLine-1).text.length):undefined
        await ui.showTextDocument(doc,{selection})
    }
    async resume() {
        const chats=await api('chats')
        if (!chats.length) return this.send({status:'No saved chats yet.'})
        const pick=await this.choose('Resume a saved chat','',chats.map(c=>({
            label:c.title||'Untitled chat',description:new Date(c.saved).toLocaleString()
        })),{filter:true})
        if(!pick)return
        if(activeRoot().uri.toString()!==this.root.uri.toString()) throw new Error('Folder changed. Refresh first.')
        const chat=chats[pick.index]
        const loaded=await api('chats/'+chat.id)
        this.thread.saved={...chat,revision:loaded.content.revision}
        this.thread.content=loaded.content
        if(this.content.items.at(-1).repository!==this.access.id)
            this.content.items.push({kind:'folder',repository:this.access.id,text:''})
        this.publish()
    }
    async dictate() {
        if (!this.mic || this.voice || this.busy || this.draft || this.closed || !workspace.isTrusted) return
        const controller=this.voice=new AbortController()
        const indicator=ui.createStatusBarItem(vscode.StatusBarAlignment.Right,100)
        indicator.name='CodeAssistant dictation'
        indicator.command='codeassistant.open'
        indicator.tooltip='Open CodeAssistant to finish or cancel dictation'
        this.send({dictating:'starting',status:''})
        try {
            const result=await this.speech.dictate(controller,phase=>{
                if (controller.signal.aborted) return
                indicator.text=phase==='recording'?'$(record) CodeAssistant recording':'$(sync~spin) Transcribing locally'
                indicator.show()
                this.send({dictating:phase})
            })
            controller.signal.throwIfAborted()
            if (result.unavailable) {
                this.mic=false
                this.send({mic:false})
                await commands.executeCommand('setContext','codeassistant.canDictate',false)
                throw new Error('Check the Windows microphone, permissions and local Whisper files, then refresh.')
            }
            this.send({transcript:result.text,status:result.text?'Transcript inserted. Review before sending.':'No speech detected. Try again.'})
        } catch(error) {
            const reason=controller.signal.reason
            if(controller.signal.aborted && typeof reason!=='string') this.send({status:'Dictation cancelled.'})
            else if(!this.closed) {
                const status='Dictation stopped. '+(controller.signal.aborted?reason:error.message)
                this.send({status,dictationError:true})
                ui.setStatusBarMessage('$(warning) '+status,15000)
            }
        } finally {
            indicator.dispose()
            this.voice=null
            this.send({dictating:false})
            if (this.syncAfterVoice) {this.syncAfterVoice=false;this.schedule()}
        }
    }
    async receive(m) {
        if (m.action==='answer') return this.finishQuestion(m)
        if (m.action==='ready' && this.pending) return this.send({busy:true,question:this.pending.question})
        if (m.action==='cancel') {this.abort?.abort();this.voice?.abort();this.finishQuestion();return}
        if (m.action==='finish') {this.voice?.finish?.();return}
        if (this.busy || this.voice || this.closed) return
        if (m.action==='ready'||m.action==='refresh') {
            this.detectMic()
            return this.sync(true)
        }
        if (m.action==='website') return openBrowser(origin+'/')
        if (m.action==='speech') {
            if(!this.speechChoices?.some(x=>x.id===m.id)) return
            try {await this.speech.select(m.id)}
            catch {this.send({status:'Could not save the speech model in user settings.'})}
            return this.detectMic()
        }
        if (m.action==='mic') return this.dictate()
        if (m.action==='detach') {
            this.detached=this.file?.name
            return this.sync()
        }
        if(m.action==='ask') await this.sync()
        if(this.busy || this.voice || this.closed)return
        const registering=m.action==='register'||m.action==='grant'
        let registered=false
        if(registering) {this.epoch++;clearTimeout(this.timer)}
        this.busy=true
        this.send({busy:true,cancellable:m.action==='ask'})
        try {
            if (registering) {
                registered=await this.authorize(m.action==='grant'&&!!m.outside)
                return
            }
            if (!this.access || !workspace.isTrusted || !workspace.workspaceFolders?.some(x=>x.uri.toString()===this.root.uri.toString()))
                throw new Error('Reopen the registered folder.')
            if (m.action==='browser') await openBrowser(this.handoff)
            if (m.action==='copy') {
                await vscode.env.clipboard.writeText(this.handoff)
                this.send({status:'Browser link copied.'})
            }
            if (m.action==='context') this.send({context:await api(this.base+'context')})
            if (m.action==='source') await this.showSource(m)
            if (m.action==='openDraft' && !this.draft) {
                const item=this.content.items[m.index]
                if(item?.repository!==this.access.id || !item.draftPath || !inDocs(item.draftPath) || !item.answer)
                    throw new Error('Reopen this draft in its original repository.')
                this.draft={path:item.draftPath}
                this.send({draft:{name:item.draftPath.slice(5),text:item.answer,locked:false},
                    status:'Edit the name or Markdown and review. Only Apply writes to disk.'})
            }
            if ((m.action==='new'||m.action==='resume')&&!this.draft) {
                if(m.action==='new') {Object.assign(this.thread,fresh());this.publish()}
                else await this.resume()
            }
            if (m.action==='ask' && !this.draft) {
                this.abort=new AbortController()
                await this.ask(m)
            }
            if (m.action==='review' && this.draft) await this.reviewDraft(m)
            if (m.action==='diff' && this.review) await this.diff()
            if (m.action==='reload' && this.draft?.version) await this.reload()
            if (m.action==='revise'||m.action==='discard') {
                await this.discard()
                if(m.action==='discard')this.draft=null
                this.send({mode:m.action})
            }
            if (m.action==='apply') await this.apply(m.id)
        } catch(e) {this.send({status:e.message})}
        finally {
            this.abort=null
            this.busy=false
            this.send({busy:false})
            // A failed POST must remain visible instead of immediately repeating the failed match.
            if (!this.draft && (!registering || registered)) await this.sync(registered,registered)
        }
    }
}

function activate(ctx) {
    let session
    ctx.subscriptions.push(workspace.registerTextDocumentContentProvider(scheme,{
        provideTextDocumentContent(uri) {
            if (!previews.has(uri.toString())) throw new Error('Review closed. Open a new review in CodeAssistant.')
            return previews.get(uri.toString())
        }
    }))
    ctx.subscriptions.push(ui.registerWebviewViewProvider('codeassistant.sidebar',{
        resolveWebviewView(panel) {
            session?.dispose()
            session=new Session(panel)
            session.bind()
        }
    },{webviewOptions:{retainContextWhenHidden:true}}))
    ctx.subscriptions.push({dispose(){session?.dispose()}})
    for (const mode of ['open','file','selection','check','microphone']) {
        ctx.subscriptions.push(commands.registerCommand('codeassistant.'+mode,async()=>{
            try {
                if(mode==='check') {
                    const root=activeRoot()
                    await connect(root)
                    ui.setStatusBarMessage('CodeAssistant connected to '+root.name,5000)
                    return true
                }
                await commands.executeCommand('codeassistant.sidebar.focus')
                if (mode==='file'||mode==='selection') {
                    if (session) {session.detached=null;session.askMode=true;session.schedule()}
                }
                if (mode==='microphone') await session?.dictate()
                return true
            } catch(error) {ui.showErrorMessage(error.message);return false}
        }))
    }
    if (ctx.extensionMode===vscode.ExtensionMode.Test)
        return {Session,get visible(){return !!session?.panel.visible},get bound(){return !!session?.access}}
}
module.exports={activate}
