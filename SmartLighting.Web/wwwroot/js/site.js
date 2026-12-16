(() => {
    "use strict";
    const byId = id => document.getElementById(id);
    const dialog = byId("dialog"), modal = bootstrap.Modal.getOrCreateInstance(dialog);
    let pending = false;
    window.ask = (title, info, action, danger = false, label = "", fields = null, origin = null, dismissText = null) => new Promise(resolve => {
        if (pending) return resolve(false);
        pending = true;
        const source = origin || document.activeElement, proceed = byId("proceed"), dismiss = byId("dismiss");
        const container = byId("dialog-fields"), parent = fields?.parentNode, after = fields?.nextSibling;
        let accepted = false;
        byId("dialog-title").textContent = title;
        byId("dialog-info").textContent = info;
        byId("dialog-label").textContent = label;
        byId("dialog-label").hidden = !label;
        proceed.className = danger ? "btn btn-outline-danger" : "btn btn-primary";
        proceed.textContent = action;
        proceed.disabled = false;
        dismiss.textContent = dismissText ?? (label.includes("409") ? "Закрити" : "Скасувати");
        if (fields) container.append(fields);
        proceed.onclick = () => {
            if (fields && !fields.reportValidity()) return;
            accepted = true;
            proceed.disabled = true;
            modal.hide();
        };
        dialog.addEventListener("shown.bs.modal", () => dismiss.focus(), { once:true });
        dialog.addEventListener("hidden.bs.modal", () => {
            if (fields) parent.insertBefore(fields, after);
            proceed.onclick = null;
            pending = false;
            source?.focus();
            resolve(accepted);
        }, { once:true });
        modal.show();
    });
    document.querySelectorAll(".job-dialog").forEach(form => {
        const submit = form.querySelector("button"), opener = document.createElement("button");
        opener.type = "button";
        opener.className = submit.className;
        opener.textContent = form.dataset.heading;
        form.before(opener);
        form.hidden = true;
        submit.hidden = true;
        form.addEventListener("submit", e => {
            if (!form.dataset.ready) {
                e.preventDefault();
                byId("proceed").click();
            }
        });
        opener.onclick = async () => {
            form.hidden = false;
            const ok = await ask(form.dataset.heading, form.dataset.summary, submit.textContent,
                submit.className.includes("danger"), "", form, opener);
            form.hidden = true;
            if (ok) {
                form.dataset.ready = "1";
                form.requestSubmit(submit);
            }
        };
    });
    // Перегляд використовує той самий Razor і форму POST, що й сторінка без JavaScript.
    const review = byId("review-dialog");
    if (review) {
        const popup = bootstrap.Modal.getOrCreateInstance(review);
        const content = review.querySelector(".modal-body");
        let origin, loadReview;
        const snapshot = f => new URLSearchParams(new FormData(f)).toString();
        const passports = new Map(Array.from(document.querySelectorAll("form[data-passport]"), f => [f,snapshot(f)]));
        const focusCancel = () => content.querySelector("[data-close-plan]")?.focus();
        review.addEventListener("shown.bs.modal",focusCancel);
        review.addEventListener("hide.bs.modal",()=>loadReview?.abort());
        review.addEventListener("hidden.bs.modal",()=>{
            content.replaceChildren();
            origin?.focus();
        });
        document.addEventListener("click",async e=>{
            const close=e.target.closest("[data-close-plan]");
            if (close && review.contains(close)) {e.preventDefault(); popup.hide(); return;}
            const a=e.target.closest("a[data-plan]");
            if (!a || e.ctrlKey || e.metaKey || e.shiftKey || e.button!==0) return;
            e.preventDefault();
            const dirty=Array.from(passports).find(([form,initial])=>snapshot(form)!==initial);
            if(dirty){
                if(!await ask("Незбережені зміни","Скасуйте перехід, щоб спочатку зберегти зміни, або відкиньте їх.","Відкинути зміни",true))return;
                dirty[0].reset();
            }
            if(!review.contains(a)) origin=a;
            loadReview?.abort();
            const request=loadReview=new AbortController();
            content.textContent="Перевіряємо склад…";
            popup.show();
            try {
                const result=await fetch(a.href,{cache:"no-store",signal:AbortSignal.any([request.signal,AbortSignal.timeout(12000)]),
                    headers:{"X-Requested-With":"XMLHttpRequest"}});
                if(!result.ok || result.redirected)throw new Error();
                const tree=new DOMParser().parseFromString(await result.text(),"text/html");
                const section=tree.querySelector("section[data-review]");
                if(!section)throw new Error();
                if(request.signal.aborted)return;
                content.replaceChildren(document.importNode(section,true));
                content.scrollTop=0;
                focusCancel();
            } catch {
                if(request.signal.aborted)return;
                const link=document.createElement("a");
                link.textContent="Відкрити повну сторінку";
                link.href=a.href;
                content.replaceChildren("Не вдалося завантажити перегляд. Дані не змінено. ",link);
                link.focus();
            }
        });
    }
    const conflict = document.querySelector("[data-conflict]");
    if (conflict) {
        conflict.focus();
        ask("Дані змінилися", conflict.dataset.conflict, conflict.textContent.trim(), false, "Конфлікт 409")
            .then(ok => { if (ok) location.assign(conflict.href); });
    }
    const toast = byId("success");
    window.notifySuccess = text => {
        toast.querySelector("span").textContent = text;
        bootstrap.Toast.getOrCreateInstance(toast).show();
    };
    if (toast.querySelector("span").textContent.trim()) notifySuccess(toast.querySelector("span").textContent);

    document.addEventListener("submit", async e => {
        const f = e.target, button = e.submitter;
        if (f.method !== "post" || e.defaultPrevented || f.hasAttribute("data-async")) return;
        if (f.dataset.busy) { e.preventDefault(); return; }
        if (f.dataset.confirm && !f.dataset.confirmed) {
            e.preventDefault();
            const revoke = button?.value === "revoke";
            const text = button?.textContent.trim() || "Підтвердити";
            if (await ask(text + "?", f.dataset.confirm, text, revoke || !!button?.className.includes("danger"), f.dataset.device, null, button)) {
                f.dataset.confirmed = "1";
                try { f.requestSubmit(button || undefined); } finally { delete f.dataset.confirmed; }
            }
            return;
        }
        f.dataset.busy = "1";
        // Keep the submitter enabled for native serialization, including actionKind.
        queueMicrotask(() => { if (e.defaultPrevented) delete f.dataset.busy; });
    });
    window.addEventListener("pageshow", () => document.querySelectorAll("form[data-busy]").forEach(f => delete f.dataset.busy));

    function showPanel(id) {
        const panel = byId(id);
        if (!panel?.matches("[data-panel]")) return;
        document.querySelectorAll("[data-panel]").forEach(p => p.hidden = p !== panel);
        document.querySelectorAll(".tabs a[href^='#']").forEach(a => {
            if (a.hash === "#" + id) a.setAttribute("aria-current", "page");
            else a.removeAttribute("aria-current");
        });
        document.querySelectorAll("[data-for-panel]").forEach(p => p.hidden = p.dataset.forPanel !== id);
        const input = document.querySelector("input[name=tab]");
        if (input) input.value = id;
    }
    const first = document.querySelector("[data-panel]");
    if (first) {
        const initial = new URLSearchParams(location.search).get("tab");
        showPanel(first.id);
        showPanel(location.hash.slice(1) || initial);
        window.addEventListener("hashchange", () => showPanel(location.hash.slice(1) || first.id));
    }

    // Keep the current list and its filters on links to related objects.
    document.addEventListener("click", e => {
        const a = e.target.closest("main a[href]");
        if (!a || a.hasAttribute("data-preserve-back") || a.classList.contains("back") || a.getAttribute("href").startsWith("#") ||
            a.origin !== location.origin || a.hasAttribute("data-conflict")) return;
        const target = new URL(a.href);
        if (!/^\/(Equipment|EquipmentAdmin|Assignments|SensorAssignments|Replacements|Operations|Events|Tasks|Maintenance|Cascade)(\/|$)/i.test(target.pathname)) return;
        if (target.pathname === location.pathname && !target.search && !target.hash) return;
        if (target.pathname === location.pathname && /^\/(Events|Tasks|Maintenance)$/.test(target.pathname)) return;
        const here = location.pathname + location.search + location.hash;
        if (here.length < 1250) {
            target.searchParams.set("back", here);
            a.href = target;
        }
    }, true);
    document.querySelectorAll("main table").forEach((table,index) => {
        if (!table.parentNode.classList.contains("table-responsive")) {
            const wrap = document.createElement("div");
            wrap.className = "table-responsive";
            table.before(wrap); wrap.append(table);
        }
        const headers = Array.from(table.tHead?.rows[0]?.cells || [], th => th.textContent.trim());
        const rows = Array.from(table.tBodies[0]?.rows || []);
        if (!headers.length || !rows.length || rows.some(r => r.cells.length !== headers.length)) return;
        table.classList.add("stack");
        for (const row of rows) Array.from(row.cells).forEach((cell,i) => cell.dataset.title = headers[i]);
        if (!table.closest("form") && !table.hasAttribute("data-server"))
            paginate(table.parentNode, rows, String(index));
    });
    document.querySelectorAll("[data-catalog]").forEach((list,index) => {
        paginate(list, Array.from(list.children), "group"+index);
    });

    function paginate(parent,rows,index) {
        const url = new URL(location.href), pageKey = "p" + index, queryKey = "q" + index;
        const search = document.createElement("input");
        const bar = document.createElement("div"), label = document.createElement("span");
        const prev = document.createElement("button"), next = document.createElement("button");
        let page = Number(url.searchParams.get(pageKey)) || 1;
        const customSearch = !parent.closest("[data-filtered]") && !document.querySelector("form[method=get] input[type=search], #Search, #SensorSearch");
        if (customSearch) {
            search.type = "search"; search.placeholder = "Пошук у списку"; search.setAttribute("aria-label",search.placeholder);
            search.className = "form-control mb-3"; search.value = url.searchParams.get(queryKey) || "";
            parent.before(search);
        }
        prev.type = next.type = "button";
        prev.textContent = "‹ Назад"; next.textContent = "Далі ›";
        prev.className = next.className = "btn btn-outline-secondary btn-sm";
        bar.className = "pager"; label.setAttribute("aria-live","polite");
        bar.append(label,prev,next); parent.after(bar);
        function draw(save) {
            const term = search.value.trim().toLocaleLowerCase("uk");
            const matches = rows.filter(row => !term || row.textContent.toLocaleLowerCase("uk").includes(term));
            const pages = Math.max(1, Math.ceil(matches.length / 15));
            page = Math.min(pages, Math.max(1, Math.floor(page)));
            const shown = new Set(matches.slice((page-1)*15,page*15));
            rows.forEach(row => row.hidden = !shown.has(row));
            label.textContent = matches.length ? "Знайдено " + matches.length + " · Сторінка " + page + " з " + pages : "Збігів немає. Змініть пошук.";
            prev.disabled = page === 1; next.disabled = page === pages;
            bar.hidden = pages === 1 && !term;
            if (!save) return;
            const current = new URL(location.href);
            current.searchParams.set(pageKey,page);
            if (term) current.searchParams.set(queryKey,search.value); else current.searchParams.delete(queryKey);
            history.replaceState(null,"",current);
        }
        search.oninput = () => { page = 1; draw(true); };
        prev.onclick = () => { page--; draw(true); };
        next.onclick = () => { page++; draw(true); };
        draw(false);
    }
})();
