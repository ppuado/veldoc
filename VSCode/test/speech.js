const assert=require('node:assert/strict')
const vscode=require('vscode')

module.exports=async function speechTest({Session}) {
    // Exercise the packaged controller with no service or physical recording.
    const messages=[]
    const panel={webview:{postMessage:m=>messages.push(m)}}
    const mock={
        probe:async()=>null,
        dictate:async(controller,notify)=>{
            notify('recording')
            await new Promise(resolve=>{
                controller.finish=resolve
                controller.signal.addEventListener('abort',resolve)
            })
            notify('transcribing')
            return {text:'Synthetic inventory instruction'}
        }
    }
    const session=new Session(panel,mock)
    await session.detectMic()
    assert.equal(messages.at(-1).mic,false)
    const length=messages.length
    await session.receive({action:'mic'})
    assert.equal(messages.length,length)
    const choices=[{id:'WhisperBaseEn',name:'Whisper Base.en'},{id:'WhisperSmallEn',name:'Whisper Small.en'}]
    let choice=choices[0]
    mock.probe=async()=>({model:choice.name,id:choice.id,choices})
    mock.select=async id=>{choice=choices.find(x=>x.id===id)}
    await session.detectMic()
    assert.equal(messages.at(-1).mic,true)
    await session.receive({action:'speech',id:'WhisperSmallEn'})
    assert.equal(messages.at(-1).speechId,'WhisperSmallEn')
    await session.receive({action:'speech',id:'invalid'})
    assert.equal(choice.id,'WhisperSmallEn')
    const first=session.receive({action:'mic'})
    assert.equal(messages.at(-1).dictating,'recording')
    await session.receive({action:'ask',text:'must be ignored'})
    await session.receive({action:'finish'})
    await first
    assert.deepEqual(messages.filter(x=>'dictating' in x).map(x=>x.dictating),
        ['starting','recording','transcribing',false])
    assert.equal(messages.find(x=>x.transcript)?.transcript,'Synthetic inventory instruction')
    assert.ok(!messages.some(x=>x.accepted || x.busy || x.content))
    messages.length=0
    const next=session.receive({action:'mic'})
    await session.receive({action:'cancel'})
    await next
    assert.ok(!messages.some(x=>x.transcript))
    assert.equal(messages.at(-1).dictating,false)
    assert.equal(session.voice,null)
    assert.equal(session.access,undefined)
    messages.length=0
    mock.dictate=async (_,notify)=>{notify('recording');throw new Error('Input disconnected.')}
    await session.receive({action:'mic'})
    assert.ok(messages.some(m=>m.dictationError && m.status.includes('Dictation stopped.')))
    assert.ok(!messages.some(m=>m.transcript || m.accepted))
    assert.equal(session.voice,null)
    session.dispose()

    // Exercise the installed bridge and real user settings only in the isolated test profile.
    const extension=vscode.extensions.getExtension('veldoc.veldoc-codeassistant')
    const speech=require(require('node:path').join(extension.extensionPath,'speech.js'))
    const inventory=await speech.probe()
    if (inventory.choices?.length===2) {
        for (const id of ['WhisperSmallEn','WhisperBaseEn']) {
            await speech.select(id)
            assert.equal((await speech.probe()).id,id)
        }
        console.log('Verified both local speech choices')
    } else console.log('Skipped hardware-dependent model picker check')

    // The real sidebar must also open when the chat endpoint is unavailable.
    assert.equal(await vscode.commands.executeCommand('codeassistant.open'),true)
}
