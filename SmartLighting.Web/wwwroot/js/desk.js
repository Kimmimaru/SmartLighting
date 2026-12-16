(() => {
"use strict";
const el=id=>document.getElementById(id), desk=el("desk"), tech=desk.dataset.tech==="1",
      dispatch=desk.dataset.dispatch==="1", form=el("manual");
const labels={Online:"На зв’язку",Offline:"Немає зв’язку",Inactive:"Деактивовано",Unassigned:"Без прив’язки",
 Healthy:"Справний",Fault:"Несправність",Valid:"Актуальні",Stale:"Застарілі",Unknown:"Невідомо",
 Automatic:"Автоматичний",Manual:"Ручний",Fallback:"Резервний",Pending:"Очікування",Confirmed:"Підтверджено",
 Timeout:"Час вичерпано",Cancelled:"Скасовано",Superseded:"Замінено",Rejected:"Відхилено",NoTargets:"Без цілей",
 InProgress:"Виконується",Partial:"Частково",NotConfirmed:"Не підтверджено",Critical:"Критична",Warning:"Увага",Info:"Інформація"};
const label=x=>labels[x]||"Невідомо", pct=x=>x==null?"Невідомо":x+" %",
 date=x=>x?new Date(x.endsWith("Z")?x:x+"Z").toLocaleString("uk-UA",{timeZone:"Europe/Kyiv"}):"—";
function node(tag,text,cls=""){const n=document.createElement(tag);n.textContent=text;n.className=cls;return n}
function link(text,href){const a=node("a",text);a.href=href;return a}
const params=new URLSearchParams(location.search);
let entity=Number(params.get("lamp")), infoKey="", rows=[], issues=[], operation=null,
 busy=false,freeze=false,fit=true,initial=true,stale=true,expired=false,noticeKey="",selectedKey="";
const filters=["zone","group","search","status"];
el("search").value=params.get("search")||"";
el("status").value=params.get("status")||"";
function remember(){
 const path=new URL(location.href);
 if(entity)path.searchParams.set("lamp",entity);else path.searchParams.delete("lamp");
 for(const name of filters){
    const value=el(name).value;
    if(value)path.searchParams.set(name,value);else path.searchParams.delete(name);
 }
 history.replaceState(null,"",path);
}
function failure(e){
 if(e.status===409) {
   ask("Дані змінилися",e.message,"Оновити карту",false,"Конфлікт 409").then(ok=>{if(ok)refresh()});
 } else if(e.status===400 && el("note")){
   el("note").hidden=false;el("note").textContent=e.message;
 } else {
   stale=true;expired=e.status===401||e.status===403;
   el("serverWarning").hidden=false;
   el("serverWarning").querySelector("span").textContent=e.status===401?"Сеанс завершився.":e.status===403?
     "Доступ змінився. Увійдіть повторно.":(e.name==="TimeoutError"?"Час очікування вичерпано. ":"Зв’язок із сервером перервано. ")+"Дані застарілі. Перед повтором перевірте результат операції.";
   el("loginAgain").hidden=!expired;
   el("loginAgain").href="/Account/Login?returnUrl="+encodeURIComponent(location.pathname+location.search);
   el("updated").textContent="Оновлення призупинено";
   if(form)form.hidden=true;
   document.querySelectorAll("#notices button[data-write]").forEach(b=>b.disabled=true);
 }
}
async function request(url,body){
 const opts={cache:"no-store",signal:AbortSignal.timeout(10000),headers:{"X-Requested-With":"XMLHttpRequest"}};
 if(body){body.set("__RequestVerificationToken",desk.querySelector('input[name="__RequestVerificationToken"]').value);opts.body=body;opts.method="POST"}
 const response=await fetch("/Operations/"+url,opts);
 if (!response.ok || response.redirected) {
   const text=response.status===409 ? (await response.text()).slice(0,250) :
      "Перевірте поля та оновіть сторінку перед повторною спробою.";
   throw Object.assign(Error(text),{status:response.redirected?401:response.status});
 }
 return response.json();
}
const map=L.map("map",{attributionControl:true,maxZoom:19}).setView([50.44,30.52],12);
const markers=new Map(), links=new Map(), buttons=new Map();
let schemeOnly=false;
const toggle=streets.attach(map,el("tileWarning"),enabled=>{
 schemeOnly=!enabled;
 for (const line of links.values()) {
   if(schemeOnly)line.addTo(map).bringToBack();else line.remove();
 }
 el("showMap").setAttribute("aria-pressed",String(enabled));
 el("scheme").setAttribute("aria-pressed",String(!enabled));
});
el("showMap").onclick=()=>toggle(true);
el("scheme").onclick=()=>toggle(false);
function select(id,pan=true){
 entity=id;
 const item=rows.find(x=>x.id===id);
 if(pan&&item?.point)map.setView(item.point,Math.max(18,map.getZoom()));
 fit=false;render();remember();
}
const colors={fault:"#e2484f",unknown:"#91a5ba",on:"#ffca32",off:"#549fec"};
const names={fault:"Несправність",unknown:"Немає даних",on:"Світить",off:"Вимкнено"};
function state(x){
 if(x.freshness!=="Valid"||x.link!=="Online")return "unknown";
 return x.health==="Fault"?"fault":x.actual==null?"unknown":x.actual>0?"on":"off";
}
function syncMarkers(matches,geo){
 const ids=new Set(geo.map(x=>x.id)),visible=new Set(matches.map(x=>x.id));
 for(const [id,m] of markers)if(!ids.has(id)){m.dot.remove();m.glow.remove();markers.delete(id)}
 for(const [id,b] of buttons)if(!visible.has(id)){b.remove();buttons.delete(id)}
 const groups=new Map(), locations=new Map();
 for(const x of geo){
   const position=x.point.join(",");
   locations.set(position,(locations.get(position)||0)+1);
   if(x.groupId==null)continue;
   if(!groups.has(x.groupId))groups.set(x.groupId,[]);
   groups.get(x.groupId).push(x);
 }
 const wanted=new Set();
 for(const points of groups.values()){
   // Only the schematic view has group guides. A curved alley may double back in longitude.
   points.sort((a,b)=>a.code.localeCompare(b.code,"uk",{numeric:true}));
   for(let i=1;i<points.length;i++){
     const pair=[points[i-1].point,points[i].point], key=pair.join(",");
     if(map.distance(...pair)>=250)continue;
     wanted.add(key);
     if(!links.has(key)){
        const line=L.polyline(pair,{color:"#7190ac",weight:2,opacity:.55,dashArray:"4 5",interactive:false});
        links.set(key,line);
        if(schemeOnly)line.addTo(map).bringToBack();
     }
   }
 }
 for(const [key,line] of links)if(!wanted.has(key)){line.remove();links.delete(key)}
 let previous=null;
 for(const x of matches){
   const chosen=x.id===entity,kind=state(x),color=colors[kind],display=names[kind]+" · "+pct(x.actual);
   if(x.point){
     const key=[x.point,chosen,display,x.code].join("|");
     let m=markers.get(x.id);
     if(!m){
       const glow=L.circleMarker(x.point,{stroke:false,interactive:false,fillOpacity:.18}).addTo(map);
       const dot=L.circleMarker(x.point,{fillOpacity:1}).addTo(map).on("click",()=>select(x.id,false));
       m={dot,glow};markers.set(x.id,m);
     }
     if(key!==m.key){
       m.key=key;
       m.glow.setLatLng(x.point).setStyle({fillColor:color}).setRadius(kind==="on"?10+x.actual*.1:0);
       m.dot.setLatLng(x.point).setRadius(chosen?10:6).setStyle({fillColor:color,color:chosen?"white":"#19334b",weight:chosen?3:1.5});
       m.dot.bindTooltip(node("span",x.code+" · "+display));
       if(chosen)m.dot.bringToFront();
     }
   }
   const warning=!x.assignmentId||x.lat==null||x.lon==null?"Без координат":!x.point?"Некоректні координати":
       !streets.plausible(x.point)?"Перевірте координати поза Києвом":locations.get(x.point.join(","))>1?"Спільна точка":
       x.demoLocation?"Змодельована точка":"";
   let b=buttons.get(x.id);
   if(!b){b=node("button","");b.onclick=()=>select(x.id);buttons.set(x.id,b)}
   const summary=[x.zone||"Без ділянки",label(x.link),warning].filter(Boolean).join(" · ");
   const key=[x.code,summary,display,chosen].join("|");
   if(b.dataset.key!==key){
     b.dataset.key=key;b.className="lamp"+(chosen?" chosen":"");b.setAttribute("aria-pressed",String(chosen));
     b.replaceChildren(node("b",x.code),node("span",summary),node("b",display));
   }
   const before=previous?previous.nextElementSibling:el("lamps").firstElementChild;
   if(before!==b)el("lamps").insertBefore(b,before);
   previous=b;
 }
}
function options(id,list){
 const sel=el(id),previous=initial?params.get(id)||"":sel.value;
 const values=Array.from(new Map(list).entries()).sort((a,b)=>a[1].localeCompare(b[1],"uk"));
 if(sel.dataset.items===JSON.stringify(values))return;
 sel.dataset.items=JSON.stringify(values);
 sel.length=1; for(const [value,text] of values)sel.add(new Option(text,value));
 sel.value=values.some(([k])=>String(k)===previous)?previous:"";
}
function render(){
 const q=el("search").value.trim().toLowerCase(), status=el("status").value;
 options("zone",rows.filter(x=>x.zoneId).map(x=>[x.zoneId,x.zone+" · №"+x.zoneId+" · "+x.city]));
 const byZone=rows.filter(x=>!el("zone").value||x.zoneId===+el("zone").value);
 options("group",byZone.filter(x=>x.groupId).map(x=>[x.groupId,x.group+" · №"+x.groupId+" · "+x.zone]));
 let matches=byZone.filter(x=>(!el("group").value||+el("group").value===x.groupId)
   &&[x.code,x.name,x.city,x.street,x.zone,x.hint,x.group].join(" ").toLowerCase().includes(q)
   &&(!status||status===x.link||status===x.mode||status===state(x)));
 const requested=entity && (initial || !rows.some(x=>x.id===entity));
 const active=matches.find(x=>x.id===entity)||(!requested?matches[0]:null);
 if(!requested||active)entity=active?.id;
 const geo=matches.filter(x=>x.point);
 if(requested&&active?.point)map.setView(active.point,18,{animate:false});
 else if(fit&&geo.length){
    const local=geo.filter(x=>streets.plausible(x.point));
    const subset=local.length&&!q&&!el("zone").value&&!el("group").value?local:geo;
    map.fitBounds(subset.map(x=>x.point),{padding:[26,26],maxZoom:17,animate:false});
 }
 initial=false;fit=false;
 el("found").textContent="Світильників — "+matches.length;
 el("mapmsg").textContent=!matches.length?"Збігів немає. Змініть фільтри.":"Без придатних координат — "+(matches.length-geo.length)+". Якщо точки збігаються, виберіть світильник у списку.";
 syncMarkers(matches,geo);
 const x=active, info=el("info");
 const nextInfo=JSON.stringify(x);
 if(nextInfo!==infoKey){info.replaceChildren();el("code").textContent=x?.code||"Збігів немає";}
 if(form)form.hidden=stale||!x?.assignmentId||!x?.isSimulated;
 if(x&&infoKey!==nextInfo){
   info.append(node("div",[x.zone,x.hint].filter(Boolean).join(" · "),"small text-muted"));
   if(x.ambiguousChannels)info.append(node("div","Неоднозначні прив’язки "+x.ambiguousChannels+". Перевірте датчики.","alert alert-warning mt-2"));
   const dl=node("dl","");
   for(const [t,v] of [["Зв’язок",label(x.link)],["Якість стану",label(x.freshness)],["Справність¹",label(x.health)],
     ["Режим¹",label(x.mode)],["Задано",pct(x.requested)],["Фактично",pct(x.actual)],["Востаннє",pct(x.last)],
     ["Освітленість",x.lux==null?"—":x.lux+" лк"],["Рух",date(x.motionAt)],["Команда",label(x.status)],
     ["Строк команди",date(x.until)],["Стан на",date(x.at)]])dl.append(node("dt",t),node("dd",v));
   info.append(dl,node("p","¹ За останнім повідомленням. Час київський.","small text-muted"),
       link("Деталі","/Equipment/Details/"+x.id));
   if(desk.dataset.admin==="1"&&x.assignmentId)info.append(link("Уточнити місце","/Assignments/Edit/"+x.id));
   if(tech&&x.isSimulated)info.append(link("Додати роботу","/Maintenance/Edit?device="+x.id));
   if(form){
     const target=x.id+"-"+x.assignmentId+"-"+x.groupId;
     if(target!==selectedKey){form.reset();selectedKey=target}
     const g=el("scope").options[1];
     g.disabled=!x.groupId;g.textContent=x.groupId?"Група №"+x.groupId+" · "+x.group:"Без групи";
   }
 }
 infoKey=nextInfo;
 const filtered=issues.filter(i=>!el("newOnly").checked||!i.ack);
 el("badge").textContent="Нових подій · "+issues.filter(i=>!i.ack).length;
 el("open-count").textContent=issues.filter(i=>!i.ack).length;
 const sig=JSON.stringify([filtered,stale]);
 if(sig!==noticeKey){
  noticeKey=sig;const n=el("notices");n.replaceChildren();
  if(!filtered.length)n.append(node("div","Немає подій за цими умовами.","text-muted"));
  for(const i of filtered){
    const row=node("div","","notice"),desc=node("div","");
    desc.append(node("b",i.code+" · "+label(i.severity)+" · №"+i.id),node("div",i.text),
     node("small",date(i.since)+" · Виявлень "+i.count+(i.ack?" · Підтверджено "+date(i.ack):" · Нове")));
    row.append(desc,link("Подія №"+i.id,"/Events/Details/"+i.id));
    if(rows.some(x=>x.id===i.device||x.controller===i.device)){
     const b=node("button","На карту","btn btn-sm btn-outline-secondary");
     b.onclick=()=>{for(const id of ["zone","group","search","status"])el(id).value="";
       select((rows.find(x=>x.id===i.device)||rows.find(x=>x.controller===i.device)).id);
       el("map").scrollIntoView({block:"center"})};
     row.append(b);
    }
    if(dispatch&&!stale&&!i.ack){
     const b=node("button","Підтвердити","btn btn-sm btn-primary");
     b.dataset.write="1";b.onclick=async()=>{if(stale)return;b.disabled=true;try{await request("Acknowledge",new URLSearchParams({id:i.id}));
       notifySuccess("Підтвердження записано. Очікуємо відновлення.");await refresh()}
       catch(e){failure(e);b.disabled=stale}}; row.append(b);
    }
    
    n.append(row);
  }
 }
}
async function refresh(){
 if(expired||busy||freeze||document.body.classList.contains("modal-open"))return; busy=true;
 try{
   const data=await request("Snapshot");
   if(freeze||document.body.classList.contains("modal-open"))return;
   rows=data.lamps.map(x=>({...x,point:streets.point(x)}));issues=data.issues;
   if(stale)noticeKey="";
   stale=false;el("serverWarning").hidden=true;render();
   el("updated").textContent="Оновлено "+new Date().toLocaleTimeString("uk-UA",{timeZone:"Europe/Kyiv"});
   if(operation&&form){
     const id=operation,r=await request("Result?id="+id);
     if(id!==operation)return;
     el("result").replaceChildren(node("b","№"+id+" · "+label(r.status)+" · "+r.count+"/"+r.rows.length));
     for(const c of r.rows)el("result").append(node("div",c.code+" · "+label(c.state)+(c.error?" · "+c.error:"")));
     if(r.status!=="InProgress")operation=null;
   }
 }catch(e){failure(e)}
 finally{busy=false}
}
if(form)form.onsubmit=async e=>{
  e.preventDefault();const x=rows.find(l=>l.id===entity);
  if(!x||freeze||stale)return;
  el("note").hidden=true;
  if(!form.elements.reason.reportValidity())return;
  const data=new URLSearchParams(new FormData(form)),group=data.get("scope")==="group";
  const cancel=e.submitter?.value==="cancel";
  data.set("lamp",x.id);data.set("assignment",x.assignmentId);data.set("cancel",cancel);
  if(group)data.set("group",x.groupId);
  if(cancel)data.set("expected",(group?x.groupCancelStamp:x.cancelStamp)||"");
  const scope=group?"групи №"+x.groupId+" «"+x.group+"» · "+x.zone:x.code;
  const details=group?" Ламп у групі — "+rows.filter(r=>r.groupId===x.groupId&&r.cancelStamp).length+".":
      x.manual==="Active"?" Задано "+pct(x.requested)+" до "+date(x.until)+".":"";
  const action=cancel?"Скасувати ручний режим":"Задати "+data.get("level")+" % на "+data.get("minutes")+" хв";
  freeze=true;
  if(!await ask(cancel?"Скасування ручного режиму":x.manual==="Active"?"Зміна ручного режиму":"Підтвердьте команду",
      action+" для "+scope+"?"+details, cancel ? "Скасувати режим" : "Задати яскравість", cancel,
      "",null,null,cancel?"Назад":null)){freeze=false;return;}
  try{const r=await request("Manual",data);operation=r.id;el("result").textContent="Операція №"+r.id+" · Очікуємо результат"}
  catch(e){failure(e)}finally{freeze=false;await refresh()}
};
for(const name of ["zone","group","search","status","newOnly"])
 el(name).oninput=()=>{if(name==="zone")el("group").value="";if(name!=="newOnly"&&!rows.some(x=>x.id===entity))entity=null;fit=name!=="newOnly";render();remember()};
el("retry").onclick=()=>{expired=false;refresh()};
refresh();setInterval(refresh,2000);
})();
