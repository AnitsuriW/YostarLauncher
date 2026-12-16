async function read(q){
 const norm=s=>s.replace(/\s+/g,'').normalize('NFKC').toLowerCase()
 const labels=q.tabs.map(norm),titles=q.titles.map(norm).filter(Boolean)
 const nodes=Array.from(document.querySelectorAll('body *')).filter(e=>{
   const r=e.getBoundingClientRect()
   return r.width>0&&r.height>0&&getComputedStyle(e).visibility==='visible'&&e.childElementCount<10
 }).reverse()
 const candidates=nodes.map(e=>[e,norm(e.textContent||'')]).filter(([,s])=>s&&s.length<240)
 const article=candidates.find(([,s])=>titles.includes(s))||candidates.find(([,s])=>s.length>=9&&titles.some(t=>t.startsWith(s.replace(/[… .]+$/g,''))))||
   candidates.find(([e,s])=>s.length>=8&&e.closest('a[href*="/news/"]')&&/[ぁ-んァ-ヶ一-龯]/.test(s)&&!labels.includes(s))
 if(!article)return null
 const title=article[0]
 const dateRe=/^(?:(?:19|20)\d{2}[年./-])?\d{1,2}[月./-]\d{1,2}日?(?:\([^)]+\))?(?:\d{1,2}:\d\d)?$/
 let date
 for(let p=title.parentElement;p&&!date;p=p.parentElement)date=candidates.find(([e,s])=>p.contains(e)&&dateRe.test(s))
 const matches=candidates.filter(([,s])=>labels.includes(s))
 const score=e=>{
   let p=e.parentElement,best=0
   for(let i=1;p&&i<6;i++,p=p.parentElement){
     const count=new Set(matches.filter(([x])=>p.contains(x)).map(x=>x[1])).size
     best=Math.max(best,count/i)
   }
   return best
 }
 matches.sort(([a],[b])=>score(b)-score(a))
 const tab=matches[0]?.[0]||title
 const css=e=>{const c=getComputedStyle(e);return {family:c.fontFamily,weight:c.fontWeight,style:c.fontStyle}}
 const styles={title:css(title),date:css(date?.[0]||title),tab:css(tab)}

 const clean=r=>{try{return Array.from(r.cssRules).map(x=>x.cssText).filter(x=>x.startsWith('@font-face')).join('\n')}catch{return ''}}
 return {styles,matched:{tab:!!matches.length,date:!!date},inline:Array.from(document.styleSheets).map(clean).join('\n'),sheets:Array.from(document.styleSheets).map(x=>x.href).filter(Boolean)}
}
module.exports=read
