const assert=require('node:assert/strict')
const vscode=require('vscode')
const fs=require('node:fs')
const path=require('node:path')

module.exports=async function registration({Session}) {
    const folder=vscode.workspace.workspaceFolders[0].uri.fsPath
    assert.equal(folder.toLowerCase(),process.env.VELDOC_FIXTURE.toLowerCase())
    const file=path.join(path.dirname(folder),'settings.json')
    const original=fs.readFileSync(file,'utf8')
    const messages=[]
    const view={showWarningMessage:async()=>undefined}
    const session=new Session({webview:{postMessage:m=>messages.push(m)}},view)
    const send=async(action,extra={})=>{
        messages.length=0
        await session.receive({action,...extra})
        return Object.assign({},...messages)
    }
    try {
        const initial=await send('ready')
        assert.equal(initial.connected,false)
        if(process.env.VELDOC_REGISTRATION_TEST==='Disabled'){
            assert.equal(initial.register,false)
            assert.match(initial.status,/disables folder registration/)
            assert.equal(fs.readFileSync(file,'utf8'),original)
            return
        }
        assert.equal(initial.register,true)
        assert.match((await send('register')).status,/cancelled/)
        assert.equal(fs.readFileSync(file,'utf8'),original)
        view.showWarningMessage=async(message,options,label)=>{
            assert.ok(message.includes(folder))
            assert.equal(options.modal,true)
            return label
        }
        // Only the private test server's generated settings are changed here.
        const changed=JSON.parse(original)
        changed.Repositories[0].Name='Modified'
        fs.writeFileSync(file,JSON.stringify(changed))
        const failed=await send('register')
        assert.match(failed.status,/Registration failed.*settings changed/)
        await session.sync()
        assert.equal(messages.findLast(m=>m.status)?.status,failed.status)
        fs.writeFileSync(file,original)
        const accepted=await send('register')
        assert.equal(accepted.connected,true,accepted.status)
        assert.equal(accepted.access.updateDocs,true)
        assert.match(accepted.status,/Registered Inventory/)
        assert.equal(JSON.parse(fs.readFileSync(file,'utf8')).Repositories.length,2)
        assert.equal((await send('refresh')).access.id,accepted.access.id)
        const answer=await send('ask',{text:'/trace Quantity'})
        assert.match(answer.content.items.at(-1).answer,/Report\.sql:1/)
        // Exercise the no-model fallback and per-document approval with a newly registered checkout.
        session.languages=[]
        view.showQuickPick=async choices=>choices.find(c=>c.layout==='linked')
        const map=await send('ask',{text:'Write docs/Map.md with an overview of this repository.'})
        const guide=map.content.items.at(-1)
        assert.match(guide.answer,/Static evidence only/)
        assert.equal(fs.existsSync(path.join(folder,'docs/Map.md')),false)
        const opened=await send('openDraft',{index:map.content.items.length-1})
        const proposed=await send('review',{text:opened.draft.text,name:opened.draft.name})
        assert.ok(proposed.review,proposed.status)
        assert.equal(fs.existsSync(path.join(folder,guide.draftPath)),false)
        const applied=await send('apply',{id:proposed.review.id})
        assert.match(applied.status,/Saved/)
        assert.equal(fs.existsSync(path.join(folder,'docs/Map.md')),false)
        assert.match(fs.readFileSync(path.join(folder,guide.draftPath),'utf8'),/Back to overview/)
        assert.equal(fs.readFileSync(path.join(folder,'docs/overview.md'),'utf8'),'# Original')
    } finally {session.dispose()}
}
