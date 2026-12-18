const assert=require('node:assert/strict')

// Drive the same asynchronous question/answer messages as panel.html.
module.exports=function sidebar(Session) {
    const messages=[]
    let next=null,previousId
    const session=new Session({webview:{postMessage(message){
        messages.push(message)
        if(!message.question)return
        const {id,options,confirmPath}=message.question
        assert.ok(next,'Unexpected sidebar question')
        assert.ok(id && id!==previousId)
        const response=next
        next=null
        const answer={action:'answer',id,index:response.index,confirmPath:response.path}
        assert.ok(response.index===null || options[response.index])
        session.receive({...answer,id:previousId})
        session.receive({...answer,index:options.length})
        if(confirmPath)session.receive({...answer,index:0,confirmPath:confirmPath+'.wrong'})
        assert.equal(session.pending?.question.id,id)
        previousId=id
        queueMicrotask(()=>{
            session.receive(answer)
            session.receive(answer)
        })
    }}})
    return {session,messages,
        choose(index,path){next={index,path}},
        async send(action,extra={}){
            messages.length=0
            await session.receive({action,...extra})
            assert.equal(next,null,'Expected a sidebar question')
            const question=messages.find(m=>m.question)?.question
            if(question)assert.equal(messages.filter(m=>m.question===null).length,1)
            return {...Object.assign({},...messages),question}
        }
    }
}
