const assert=require('node:assert/strict')
const vscode=require('vscode')
const fs=require('node:fs')
const path=require('node:path')

// Exercise the packaged panel controller with real editor buffers and API calls.
// Only the webview message transport and saved-chat picker are scripted.
module.exports=async function workflow(extension,editor) {
    const root=vscode.workspace.workspaceFolders[0].uri.fsPath
    assert.equal(root.toLowerCase(),process.env.VELDOC_FIXTURE.toLowerCase())
    const file=path.join(root,'docs','overview.md')
    const text=()=>fs.readFileSync(file,'utf8')
    assert.equal(text(),'# Original')
    let receive
    const replies=[]
    const view={
        showQuickPick:async list=>list[0]
    }
    async function send(action,body={}) {
        replies.length=0
        await receive({action,...body})
        return Object.assign({},...replies)
    }
    const {Session}=extension.exports
    const session=new Session({webview:{postMessage:m=>replies.push(m)}},view)
    receive=m=>session.receive(m)
    await vscode.window.showTextDocument(editor.document)
    editor.selection=new vscode.Selection(0,0,0,6)
    const state=await send('ready')
    assert.equal(state.file.name,'Report.sql')
    assert.equal(state.file.lines,'1–1')
    assert.ok(state.models.length)
    assert.ok(state.templates.length)
    assert.equal((await send('detach')).file,null)
    session.detached=null
    const answer=await send('ask',{text:'What quantity does this report return? Answer in digits.'})
    assert.ok(/\b8\b/.test(answer.content?.items[0].answer),'Expected the sample quantity')
    assert.ok(answer.content.items[0].text.includes('SELECT'))
    assert.match(answer.handoff,/^https:\/\/localhost:\d+\/#root=[a-f0-9]{32}&chat=[a-f0-9-]{36}$/)
    await send('new')
    const resumed=await send('resume')
    assert.equal(resumed.handoff,answer.handoff)
    assert.ok(resumed.content.items[0].sources.includes('Report.sql'))
    await send('source',{name:'Report.sql',index:0})
    assert.equal(vscode.window.activeTextEditor.document.uri.fsPath,editor.document.uri.fsPath)
    const trace=await send('ask',{text:'/trace Quantity',investigate:true,references:[]})
    assert.match(trace.content.items.at(-1).answer,/Report\.sql:1/)
    const overview=await send('ask',{text:'Create new Markdown file in docs, call it OverviewGuide, and give me an overview of this repository.'})
    assert.equal(overview.content.items.at(-1).draftPath,'docs/OverviewGuide.md',overview.status)
    assert.ok(replies.some(r=>r.partial?.includes('Analysing')))
    assert.match(overview.content.items.at(-1).answer,/Report\.sql#L1/)
    const editable=await send('openDraft',{index:overview.content.items.length-1})
    assert.equal(editable.draft?.name,'OverviewGuide.md',editable.status)
    assert.ok(editable.draft.text.trim().length && !editable.draft.locked)
    assert.equal(fs.existsSync(path.join(root,'docs','OverviewGuide.md')),false)
    await send('discard')
    view.showQuickPick=async list=>list[1]
    const linked=await send('ask',{text:'Write docs/Linked.md with an overview of this repository.'})
    const guide=linked.content.items.at(-1)
    assert.match(guide.draftPath,/^docs\/Linked-Guide-\d+\.md$/)
    assert.match(guide.answer,/\[Back to overview\]\(Linked\.md\)/)
    assert.ok(!fs.existsSync(path.join(root,guide.draftPath)))
    const opened=await send('openDraft',{index:linked.content.items.length-1})
    assert.equal(opened.draft.text,guide.answer)
    await send('discard')
    view.showQuickPick=async()=>undefined
    const cancelled=await send('ask',{text:'Write docs/Another.md with an overview of this repository.'})
    assert.match(cancelled.content.items.at(-1).answer,/cancelled/)
    const doc=await vscode.workspace.openTextDocument(file)
    await vscode.window.showTextDocument(doc)
    const result=await send('ask',{document:true,text:'Add a one-line usage example.'})
    assert.ok(result.draft?.locked && result.draft.text,'Expected a draft')
    const review=await send('review',{text:result.draft.text})
    async function diffText(review) {
        assert.ok(review.review,review.status)
        for (let attempt=0;attempt<50;attempt++) {
            const diff=vscode.window.tabGroups.all.flatMap(g=>g.tabs).map(t=>t.input)
                .find(t=>t instanceof vscode.TabInputTextDiff && t.original.path.includes(review.review.id))
            if(diff) {
                assert.equal(diff.original.scheme,'codeassistant-review')
                return Promise.all([diff.original,diff.modified].map(async uri=>
                    (await vscode.workspace.openTextDocument(uri)).getText().replace(/\r\n/g,'\n')))
            }
            await new Promise(resolve=>setTimeout(resolve,100))
        }
        assert.fail('Expected a native review diff')
    }
    assert.equal((await diffText(review))[0],'# Original')
    const change=new vscode.WorkspaceEdit()
    change.insert(doc.uri,doc.lineAt(0).range.end,' from the editor')
    assert.ok(await vscode.workspace.applyEdit(change))
    assert.match((await send('apply',{id:review.review.id})).status,/unsaved/)
    assert.equal(text(),'# Original')
    assert.ok(await doc.save())
    assert.match((await send('apply',{id:review.review.id})).status,/changed/)
    assert.equal(text(),'# Original from the editor')
    assert.equal((await send('reload')).latest,text())
    const merged=text()+'\n\nUsage example'
    const next=await send('review',{text:merged})
    assert.deepEqual(await diffText(next),[text(),merged])
    assert.match((await send('apply',{id:next.review.id})).status,/Saved/)
    assert.equal(text(),merged)
    await vscode.window.showTextDocument(editor.document)
    editor.selection=new vscode.Selection(0,0,0,0)
    const generated=await send('ask',{document:true,text:'Document the SQL procedure in one sentence.'})
    assert.equal(generated.draft?.name,'Report.md')
    assert.ok(generated.draft.text.includes('../Report.sql'))
    assert.equal(fs.existsSync(path.join(root,'docs','Report.md')),false)
    await send('discard')
    view.showWarningMessage=async()=>undefined
    await send('ask',{text:'Create a folder under docs called Guides'})
    assert.ok(!fs.existsSync(path.join(root,'docs','Guides')))
    view.showWarningMessage=async()=> 'Apply'
    await send('ask',{text:'Create folder docs/Guides'})
    assert.ok(fs.existsSync(path.join(root,'docs','Guides')))
    const starter=await send('ask',{text:'Create file docs/Guides/Sample.md'})
    assert.equal(starter.draft.name,'Guides/Sample.md')
    const pending=await send('review',{name:starter.draft.name,text:starter.draft.text})
    await send('apply',{id:pending.review.id})
    const moved=path.join(root,'docs','Next','New.md')
    await send('ask',{text:'Move docs/Guides/Sample.md to docs/Next/New.md'})
    assert.ok(fs.existsSync(moved))
    await send('ask',{text:'Open docs/Next/New.md'})
    assert.equal(vscode.window.activeTextEditor.document.uri.fsPath,moved)
    view.showInputBox=async()=>undefined
    await send('ask',{text:'Delete docs/Next/New.md'})
    assert.ok(fs.existsSync(moved))
    view.showInputBox=async()=>'docs/Next/New.md'
    await send('ask',{text:'Delete docs/Next/New.md'})
    assert.ok(!fs.existsSync(moved))
    const trash=path.join(root,'.codeassistant','trash')
    assert.ok(fs.existsSync(path.join(trash,fs.readdirSync(trash)[0],'docs','Next','New.md')))
    session.dispose()
    await vscode.window.showTextDocument(editor.document)
}
