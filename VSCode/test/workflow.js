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
    let receive,dispose
    const replies=[]
    const view={
        createWebviewPanel:()=>({
            onDidDispose:f=>dispose=f,
            webview:{onDidReceiveMessage:f=>receive=f,postMessage:m=>replies.push(m)}
        }),
        showQuickPick:async list=>list[0]
    }
    async function send(action,body={}) {
        replies.length=0
        await receive({action,...body})
        return Object.assign({},...replies)
    }
    const {open}=require(path.join(extension.extensionPath,'extension.js'))
    await open('selection',view)
    assert.equal((await send('ready')).attachment,'Report.sql')
    const answer=await send('ask',{text:'What quantity does this report return? Answer in digits.'})
    assert.ok(/\b8\b/.test(answer.content?.items[0].answer),'Expected the sample quantity')
    assert.match(answer.handoff,/^https:\/\/localhost:\d+\/#root=[a-f0-9]{32}&chat=[a-f0-9-]{36}$/)
    await send('new')
    const resumed=await send('resume')
    assert.equal(resumed.handoff,answer.handoff)
    assert.ok(resumed.content.items[0].sources.includes('Report.sql'))
    await send('source',{name:'Report.sql',index:0})
    assert.equal(vscode.window.activeTextEditor.document.uri.fsPath,editor.document.uri.fsPath)
    const result=await send('ask',{text:'Edit docs/overview.md to add a one-line usage example.'})
    assert.ok(result.draft?.locked && result.draft.text,'Expected a draft')
    const review=await send('review',{text:result.draft.text})
    assert.equal(review.review?.before,'# Original')
    const doc=await vscode.workspace.openTextDocument(file)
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
    assert.equal(next.review.before,text())
    assert.equal(next.review.text,merged)
    assert.match((await send('apply',{id:next.review.id})).status,/Saved/)
    assert.equal(text(),merged)
    dispose()
    await vscode.window.showTextDocument(editor.document)
}
