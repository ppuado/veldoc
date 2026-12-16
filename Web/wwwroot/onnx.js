// ORT Web copies inline tensors while parsing a graph. For the pinned 1.9 GB Q4
// conversion that exhausts the 32-bit WASM heap. Keep raw weights as external
// Uint8Array views of the same response and pass only the graph to the parser.
// No persistent cache, new conversion or second model download is involved.
function* fields(data) {
    let at = 0
    function read() {
        let number = 0
        for (let i=0; i<10 && at<data.length; i++) {
            const b=data[at++]
            number += (b & 127) * 128**i
            if (b<128) return number
        }
        throw new Error('Invalid ONNX varint')
    }
    while (at < data.length) {
        const start=at, tag=read(), wire=tag%8
        let bytes
        if (wire===2) {
            const size=read()
            bytes=data.subarray(at,at+size)
            at += size
        } else if (wire===0) read()
        else if (wire===1) at+=8
        else if (wire===5) at+=4
        else throw new Error('Unsupported ONNX wire type')
        if (at>data.length) throw new Error('Truncated graph')
        yield {number:Math.floor(tag/8),bytes,raw:data.subarray(start,at)}
    }
}
function join(parts) {
    const output = new Uint8Array(parts.reduce((n,p)=>n+p.length,0))
    let offset=0
    for (const part of parts) { output.set(part,offset); offset+=part.length }
    return output
}
function field(number,bytes) {
    const header=[number*8+2]
    let n=bytes.length
    while (n>=128) { header.push(128+n%128); n=Math.floor(n/128) }
    return join([[...header,n],bytes])
}
export function separateWeights(model) {
    const externalData=[], encode=text=>new TextEncoder().encode(text)
    function tensor(data) {
        const parts=[]
        for (const t of fields(data)) {
            if (t.number===14) continue // Ignore the inline graph's explicit DEFAULT location.
            if (t.number!==9 || t.bytes.length<65536) { parts.push(t.raw); continue }
            const path='weight'+externalData.length
            externalData.push({path,data:t.bytes})
            // TensorProto.external_data (13) and data_location = EXTERNAL (14).
            for (const [key,value] of [['location',path],['offset','0'],['length',String(t.bytes.length)]])
                parts.push(field(13,join([field(1,encode(key)),field(2,encode(value))])))
            parts.push([112,1])
        }
        return field(5,join(parts))
    }
    function graph(data) {
        return field(7,join(Array.from(fields(data),f=>f.number===5 ? tensor(f.bytes) : f.raw)))
    }
    const bytes=join(Array.from(fields(model),f=>f.number===7 ? graph(f.bytes) : f.raw))
    if (!externalData.length) throw new Error('Expected a Q4 graph with inline tensor data')
    return {bytes,externalData}
}

function integer(number,value) {
    const result=number<16 ? [number*8] : [128+number*8%128,Math.floor(number/16)]
    while (value>=128) { result.push(128+value%128); value=Math.floor(value/128) }
    return [...result,value]
}
const textField=(number,value)=>field(number,new TextEncoder().encode(String(value)))

// The CPU kernel can expand the entire 200064 x 3072 projection into floats.
// Partition its independent vocabulary rows and concatenate in their original
// order to bound temporary allocations in the 32-bit WASM heap.
function splitProjection(graph) {
    const chunks=16, rows=200064/chunks
    const label=f=>new TextDecoder().decode(f.bytes)
    const prefix='model_embed_tokens_weight_'
    const weights=[prefix+'quant_matmul',prefix+'scales',prefix+'zp']
    const output=[]
    for (const f of fields(graph)) {
        if (f.number!==1 && f.number!==5) { output.push(f.raw); continue }
        const list=Array.from(fields(f.bytes))
        if (f.number===5) {
            const name=label(list.find(x=>x.number===8))
            if (!weights.includes(name)) { output.push(f.raw); continue }
            if (name===weights[1]) output.push(f.raw)
            const meta={}
            for (const e of list.filter(x=>x.number===13)) {
                const [key,value]=Array.from(fields(e.bytes))
                meta[label(key)]=label(value)
            }
            const length=Number(meta.length)/chunks
            if (!Number.isInteger(length)) throw new Error('Unexpected projection dimensions')
            for (let i=0;i<chunks;i++) {
                const part=list.filter(x=>x.number!==13).map((x,index)=>index===0 ? integer(1,rows) :
                    x.number===8 ? textField(8,name+i) : x.raw)
                for(const [k,v] of Object.entries({...meta,offset:Number(meta.offset)+length*i,length}))
                    part.push(field(13,join([textField(1,k),textField(2,v)])))
                output.push(field(5,join(part)))
            }
        } else if (list.some(x=>x.number===2 && label(x)==='logits')) {
            const inputs=[]
            for(let i=0;i<chunks;i++) {
                inputs.push(textField(1,'scores'+i))
                output.push(field(1,join(list.map(x=>{
                    if(x.number===1 && weights.includes(label(x))) return textField(1,label(x)+i)
                    if(x.number===2) return textField(2,'scores'+i)
                    if(x.number===3) return textField(3,'project'+i)
                    if(x.number===5 && label(Array.from(fields(x.bytes))[0])==='N')
                        return field(5,join([textField(1,'N'),integer(3,rows),integer(20,2)]))
                    return x.raw
                }))))
            }
            output.push(field(1,join([...inputs,textField(2,'logits'),textField(4,'Concat'),
                field(5,join([textField(1,'axis'),integer(3,2),integer(20,2)]))])))
        } else output.push(f.raw)
    }
    return join(output)
}

// The pinned Phi export describes four-bit data with packed UINT8 dimensions
// and a bits attribute. ORT Web 1.22 expects UINT4 with the logical dimensions
// when zero points are present. The external bytes and scales stay unchanged.
export function phiGraph(model) {
    const decoder = new TextDecoder()
    const zp='model_embed_tokens_weight_zp'
    const gatherZp=new TextEncoder().encode(zp+'_uint4')
    const name = (fieldsList,number)=>decoder.decode(fieldsList.find(f=>f.number===number)?.bytes)
    let adapted = 0
    function node(data) {
        const entries = Array.from(fields(data))
        if (name(entries,4)!=='GatherBlockQuantized') return data
        const parts = []
        for (const entry of entries) {
            if (entry.number===1 && decoder.decode(entry.bytes)===zp) {
                parts.push(field(1,gatherZp))
                continue
            }
            if (entry.number===5) {
                const attr=Array.from(fields(entry.bytes))
                if (name(attr,1)==='bits') {
                    const bits=attr.find(f=>f.number===3)?.raw
                    if (bits?.length!==2 || bits[1]!==4) throw new Error('Unsupported embedding precision')
                    adapted++
                    continue
                }
            }
            parts.push(entry.raw)
        }
        return join(parts)
    }
    function tensor(data) {
        const entries=Array.from(fields(data))
        const key=name(entries,8)
        if (!['model_embed_tokens_weight_quant',zp].includes(key)) return field(5,data)
        const dims=entries.filter(f=>f.number===1)
        const type=entries.find(f=>f.number===2)
        if (dims.length!==2 || type?.raw[1]!==2) throw new Error('Unexpected Phi embedding shape')
        type.raw=integer(2,21)
        dims[1].raw=integer(1,key===zp ? 96 : 3072)
        // The output projection also uses the zero points as packed UINT8.
        if (key===zp) entries.find(f=>f.number===8).raw=field(8,gatherZp)
        const updated=field(5,join(entries.map(f=>f.raw)))
        return key===zp ? join([field(5,data),updated]) : updated
    }
    const graph = data=>join(Array.from(fields(data),f=>f.number===1 ? field(1,node(f.bytes)) :
        f.number===5 ? tensor(f.bytes) : f.raw))
    const bytes=join(Array.from(fields(model),f=>f.number===7 ? field(7,splitProjection(graph(f.bytes))) : f.raw))
    if (adapted!==1) throw new Error('Unexpected Phi graph revision')
    return {bytes}
}

// ORT Web loads external initializers but looks for Constant attributes on a
// native filesystem. The pinned MHA graph stores four rotary tables in the
// tail of shard 1. Inline only those tensors, including the If subgraphs.
export async function loadPhiGpuGraph(path) {
    const start=948436992, end=974389248
    const response=await fetch(path+'_data_1',{headers:{Range:'bytes='+start+'-'+(end-1)}})
    if (response.status!==206) throw new Error('Expected local shard range')
    const tables=new Uint8Array(await response.arrayBuffer())
    const graph=await fetch(path)
    if (!graph.ok || tables.length!==end-start) throw new Error('Missing Phi GPU data')
    const decoder=new TextDecoder()
    let count=0
    function tensor(bytes) {
        const parts=Array.from(fields(bytes))
        const meta={}
        for(const f of parts.filter(p=>p.number===13)) {
            const [key,value]=Array.from(fields(f.bytes))
            meta[decoder.decode(key.bytes)]=decoder.decode(value.bytes)
        }
        if (!meta.location) return bytes
        const first=Number(meta.offset)-start, last=first+Number(meta.length)
        if (meta.location!=='model_q4f16.onnx_data_1' || first<0 || last>tables.length || !(first<last))
            throw new Error('Unexpected Phi GPU table')
        count++
        return join([...parts.filter(p=>p.number!==13 && p.number!==14).map(p=>p.raw),
            field(9,tables.subarray(first,last))])
    }
    function rewrite(data,kind) {
        const children={model:{7:'graph'},graph:{1:'node'},node:{5:'attribute'},attribute:{5:'tensor',6:'graph'}}
        return join(Array.from(fields(data),f=>{
            // Ignore export-time intermediate shapes. ORT infers them from the
            // actual sequence length, while graph inputs and outputs stay intact.
            if (kind==='graph' && f.number===13) return new Uint8Array()
            const child=children[kind][f.number]
            if (!child) return f.raw
            return field(f.number,child==='tensor' ? tensor(f.bytes) : rewrite(f.bytes,child))
        }))
    }
    const bytes=rewrite(new Uint8Array(await graph.arrayBuffer()),'model')
    if (count!==4) throw new Error('Unexpected Phi GPU revision')
    return {bytes}
}

export async function loadGraph(url,progress,phi=false) {
    const response=await fetch(url,{cache:'no-store'})
    if (!response.ok) throw new Error('Model unavailable')
    const size=Number(response.headers.get('Content-Length'))
    if (!size || size>=2**31) throw new Error('Invalid model length')
    const source=new Uint8Array(size), reader=response.body.getReader()
    let at=0, last=0
    while (true) {
        const {done,value}=await reader.read()
        if (done) break
        source.set(value,at)
        at+=value.length
        const percent=Math.floor(100*at/size)
        if (percent!==last) progress(last=percent)
    }
    if (at!==size) throw new Error('Incomplete model')
    return phi ? phiGraph(source) : separateWeights(source)
}
