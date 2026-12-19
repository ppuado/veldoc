// Exercise the actual sidebar DOM offline, with the VS Code transport replaced.
const path=require('node:path')
const {pathToFileURL}=require('node:url')

module.exports=async function panel({call,evaluate,wait}){
    await call('Page.enable')
    await call('Emulation.setDeviceMetricsOverride',{width:320,height:720,deviceScaleFactor:1,mobile:false})
    await call('Page.addScriptToEvaluateOnNewDocument',{source:
        'const outgoing=[];window.acquireVsCodeApi=()=>({postMessage:m=>outgoing.push(m)})'})
    const url=pathToFileURL(path.join(__dirname,'../panel.html')).href
    await call('Page.navigate',{url})
    await wait("typeof outgoing!=='undefined' && outgoing[0]?.action==='ready'")
    const result=await evaluate('('+exercise.toString()+')()')
    if(result!=='passed')throw Error(result||'Sidebar script did not complete')
    console.log('Sidebar layout, registration, cancellation, history filter and exact-path checks passed.')
}

function exercise(){
    const send=data=>window.dispatchEvent(new MessageEvent('message',{data}))
    const check=(value,name)=>{if(!value)throw Error(name)}
    const last=()=>outgoing.at(-1)
    const close=()=>{send({question:null});send({busy:false})}
    const ask=question=>{send({busy:true});send({question})}
    const type=(id,value)=>{
        el(id).value=value
        el(id).dispatchEvent(new Event('input'))
    }
    try {
        send({connected:false,register:true})
        ask({id:'register',title:'Register?',detail:'Inventory',options:[{label:'Register and enable docs'}]})
        check(el('confirm').offsetHeight && !el('setup').offsetHeight,'offline setup confirmation')
        el('dismiss').click()
        check(last().index===null,'cancel')
        close()
        send({connected:true,access:{id:'repo'},models:[],templates:[],
            content:{items:[{kind:'turn',text:'/overview'}]}})
        el('prompt').value='Unsent note'
        const question={id:'layout',title:'How should I document this repository?',detail:'docs/Overview.md',
            options:[{label:'One document',description:'One file'},{label:'Linked guides',description:'Separate drafts'}]}
        ask(question)
        const choices=el('choices').children
        check(choices.length===2 && !choices[1].disabled && choices[1].offsetHeight,'layout options')
        check(!el('compose').offsetHeight && !el('activity').offsetHeight,'waiting for user')
        check(document.activeElement===el('decisionTitle'),'question focus')
        choices[1].click()
        choices[0].click()
        check(last().id==='layout' && last().index===1 && outgoing.length===3,'one response')
        close()
        check(el('prompt').value==='Unsent note' && el('compose').offsetHeight,'composer restored')
        ask({id:'history',title:'Saved chats',filter:true,options:[{label:'Report'},{label:'<img>Inventory'}]})
        type('chatFilter','inventory')
        check(choices[0].hidden && !choices[1].hidden && !el('choices').querySelector('img'),'filter and literal title')
        document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))
        check(last().id==='history' && last().index===null,'escape')
        close()
        const trash={id:'trash',title:'Move to trash?',confirmPath:'docs/Report.md',options:[{label:'Apply'}]}
        ask(trash)
        type('confirmPath','docs/report.md')
        send({mic:true})
        check(el('confirm').disabled,'wrong path')
        type('confirmPath',trash.confirmPath)
        send({question:trash})
        el('confirm').click()
        check(last().confirmPath===trash.confirmPath && last().index===0,'exact path survives refresh')
        close()
        send({dictating:'starting',status:''})
        send({dictating:'recording'})
        check(el('finish').offsetHeight && el('phase').textContent==='Recording','visible finish')
        check(/^\d+:\d\d$/.test(el('elapsed').textContent),'elapsed time without cutoff')
        el('finish').click()
        check(last().action==='finish','manual finish')
        send({dictating:'transcribing'})
        check(el('finish').hidden && !el('cancel').hidden,'cancel while transcribing')
        send({transcript:'a'.repeat(8100),status:'Inserted'})
        send({dictating:false})
        check(el('prompt').value.length>8100 && el('status').textContent.includes('split'),'long transcript retained')
        send({status:'Dictation stopped.',dictationError:true})
        check(el('status').classList.contains('interrupted'),'interruption warning')
        return 'passed'
    } catch(error){return error.message}
}
