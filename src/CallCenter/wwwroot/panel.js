'use strict';
const $ = id => document.getElementById(id);
const api = '/dashboard/api/';
const statuses = {Active:'تحت پوشش', Inactive:'خارج از پوشش', NoSpeech:'بدون گفتار',
    MultipleCities:'چند شهر', UnknownCity:'شهر نامشخص'};
const fa = n => n.toLocaleString('fa-IR');
const time = date => new Date(date).toLocaleTimeString('fa-IR');
const elapsed = n => n == null ? '—' : fa(n / 1000) + ' ثانیه';
function element(tag, value, style = '') {
    const node = document.createElement(tag);
    node.textContent = value;
    node.className = style;
    return node;
}
async function request(url, options = {}) {
    const result = await fetch(url, {cache:'no-store', ...options});
    if (!result.ok) {
        const problem = await result.json().catch(() => ({}));
        throw Error(problem.detail || problem.title || 'درخواست انجام نشد.');
    }
    return result;
}
async function read(path) { return (await request(api + path)).json(); }
let selected, previous, entries = [];
function show(item) {
    $('heading').textContent = selected ? 'جزئیات درخواست' : 'آخرین درخواست';
    const streaming = item.source === '۶۲۰';
    if (streaming) $('heading').textContent += ' · داخلی ۶۲۰';
    $('sttLabel').textContent = streaming ? 'شنیدن و رونویسی' : 'گفتار به متن';
    $('ttsLabel').textContent = streaming ? 'شروع تولید تا پخش' : 'تولید صدا';
    $('totalLabel').textContent = streaming ? 'کل نوبت' : 'زمان کل API';
    $('streamTiming').hidden = !streaming;
    $('streamTiming').textContent = 'از تشخیص پایان گفتار تا ارسال اولین بستهٔ پاسخ به تلفن · ' + elapsed(item.firstAudio);
    if (streaming && item.maxGapMs != null)
        $('streamTiming').textContent += ' | بیشترین فاصلهٔ ارسال بسته‌ها · ' + fa(item.maxGapMs) + ' میلی‌ثانیه';
    $('back').hidden = !selected;
    $('stage').textContent = item.stage;
    $('stage').className = item.stage.startsWith('خطا') ? 'pill bad' : 'pill good';
    $('heard').textContent = item.status === 'NoSpeech' ? 'گفتاری تشخیص داده نشد.' : item.transcript ?? '—';
    $('city').textContent = item.city || '—';
    $('corrected').hidden = !item.correction;
    $('corrected').textContent = item.correction ? 'اصلاح شنیدار به ' + item.correction : '';
    $('reply').textContent = [item.intro, item.reply].filter(Boolean).join(' ') || '—';
    $('coverage').textContent = statuses[item.status] || 'بدون نتیجه';
    $('coverage').className = 'pill ' + (item.status === 'Active' ? 'good' : item.status === 'Inactive' ? 'bad' : '');
    for (const key of ['stt','recognition','tts','total']) $(key).textContent = elapsed(item[key]);
}
$('back').onclick = () => { selected = null; show(entries[0]); };
function render() {
    if (!entries.length) return;
    if (!entries.some(x => x.id === selected)) selected = null;
    show(entries.find(x => x.id === selected) || entries[0]);
    $('history').replaceChildren(...entries.map(item => {
        const row = element('button','','row');
        row.append(element('small',time(item.started)), element('small',item.source),
            element('span', (item.transcript || item.stage).slice(0,42)),
            element('b',item.city || '—'), element('small',item.stage.startsWith('خطا') ? item.stage : statuses[item.status] || item.stage));
        row.onclick = () => { selected = item.id; show(item); window.scrollTo(0,0); };
        if (!item.transcript?.trim() || item.total == null) return row;
        const group = element('div','','historyActions');
        const fix = element('button','اصلاح شنیدار');
        fix.onclick = () => openRules(item.transcript);
        group.append(row, fix);
        return group;
    }));
}
let sampleState;
function updateSample(state) {
    if (!state || state === sampleState) return;
    sampleState = state;
    const player = $('sample');
    player.pause();
    player.removeAttribute('src');
    player.hidden = true;
    if (state === 'off') {
        $('sampleInfo').textContent = 'فقط برای تماس آزمایشی خودتان. یک فایل WAV تا ۵ دقیقه در حافظه می‌ماند.';
        $('capture').textContent = 'گرفتن نمونهٔ بعدی';
    } else if (state === 'armed') {
        $('sampleInfo').textContent = 'تا ۲ دقیقه منتظر اولین فایل WAV هستیم. با ۶۱۰ تماس بگیرید.';
        $('capture').textContent = 'لغو';
    } else {
        const row = entries.find(x => x.id === state);
        $('sampleInfo').textContent = row ? 'صدای ورودی درخواست ' + time(row.started) : 'صدای ورودی آزمایشی';
        player.src = api + 'sample/' + state;
        player.hidden = false;
        $('capture').textContent = 'حذف نمونه';
    }
    player.load();
    $('capture').disabled = false;
}
$('capture').onclick = async () => {
    $('capture').disabled = true;
    $('sampleError').textContent = '';
    try {
        await request(api + 'sample', {method:sampleState === 'off' ? 'POST' : 'DELETE', headers:{'X-Dashboard':'1'}});
        sampleState = null;
    } catch {
        $('sampleError').textContent = 'درخواست انجام نشد.';
        $('capture').disabled = false;
    }
};
let citiesLoaded = false;
async function poll() {
    try {
        const live = await request(api + 'live');
        entries = await live.json();
        updateSample(live.headers.get('X-Test-Recording'));
        const json = JSON.stringify(entries);
        if (previous !== json) {
            if (!entries.length && previous) return location.reload();
            render();
            previous = json;
        }
        if (!citiesLoaded) {
            const cities = await read('cities');
            $('cities').replaceChildren(...cities.map(city => {
                const row = element('div','','row');
                row.append(element('span',city.cityName), element('span',city.isActive ? 'فعال' : 'غیرفعال',
                    city.isActive ? 'pill good' : 'pill bad'));
                return row;
            }));
            citiesLoaded = true;
        }
        $('online').textContent = '● API متصل';
        $('online').className = 'pill good';
        $('clock').textContent = new Date().toLocaleDateString('fa-IR',{dateStyle:'long'}) + '  ·  ' + time(Date.now());
    } catch {
        $('online').textContent = 'قطع ارتباط';
        $('online').className = 'pill bad';
    } finally { setTimeout(poll, document.hidden ? 5000 : 1000); }
}
poll();

let audioUrl;
async function test(options, suffix = '') {
    selected = null;
    $('mic').disabled = $('send').disabled = true;
    $('notice').textContent = 'در حال پردازش…';
    $('audio').hidden = true;
    $('audio').pause();
    try {
        const response = await request('/api/voice-coverage' + suffix, {method:'POST', ...options});
        if (audioUrl) URL.revokeObjectURL(audioUrl);
        audioUrl = URL.createObjectURL(await response.blob());
        $('audio').src = audioUrl;
        $('audio').hidden = false;
        $('notice').textContent = 'پاسخ صوتی آماده است.';
    } catch (e) { $('notice').textContent = e.message; }
    finally { $('mic').disabled = $('send').disabled = false; }
}
$('test').onsubmit = event => {
    event.preventDefault();
    if ($('sentence').value.trim()) test({headers:{'Content-Type':'application/json'},
        body:JSON.stringify({transcript:$('sentence').value})}, '/text');
};
let recorder;
$('mic').onclick = async () => {
    if (recorder?.state === 'recording') { recorder.stop(); return; }
    let stream;
    $('mic').disabled = $('send').disabled = true;
    try {
        const type = ['audio/webm','audio/ogg','audio/mp4'].find(t => MediaRecorder.isTypeSupported(t));
        if (!type) throw Error();
        stream = await navigator.mediaDevices.getUserMedia({audio:true});
        const current = recorder = new MediaRecorder(stream,{mimeType:type});
        const chunks = [];
        current.ondataavailable = e => chunks.push(e.data);
        current.onstop = () => {
            clearTimeout(timer);
            stream.getTracks().forEach(t => t.stop());
            $('mic').textContent = 'ضبط صدا';
            const body = new FormData();
            body.append('audio',new Blob(chunks,{type}),'test.' + type.split('/')[1]);
            test({body});
        };
        current.start();
        const timer = setTimeout(() => { if (current.state === 'recording') current.stop(); },20000);
        $('mic').disabled = false;
        $('mic').textContent = 'توقف و ارسال';
        $('notice').textContent = 'در حال ضبط، حداکثر ۲۰ ثانیه';
    } catch {
        stream?.getTracks().forEach(t => t.stop());
        $('mic').disabled = $('send').disabled = false;
        $('notice').textContent = 'دسترسی میکروفون و پشتیبانی مرورگر را بررسی کنید.';
    }
};

let editing;
function reset() {
    editing = null;
    $('edit').reset();
    $('save').textContent = 'افزودن دستگاه';
    $('cancel').hidden = true;
    $('error').textContent = '';
}
$('cancel').onclick = reset;
async function devices() {
    try {
        const data = await read('devices');
        $('storage').textContent = data.persistent ? 'ذخیره در SQL Server' : 'حالت آزمایشی • با توقف برنامه فهرست دستگاه‌ها پاک می‌شود.';
        $('list').replaceChildren(...data.items.map(device => {
            const row = element('div','','row');
            const change = element('button','ویرایش');
            const remove = element('button','حذف','danger');
            change.onclick = () => {
                editing = device.id;
                $('name').value = device.name;
                $('active').checked = device.active;
                $('save').textContent = 'ذخیره';
                $('cancel').hidden = false;
                $('name').focus();
            };
            remove.onclick = () => {
                if (confirm('«' + device.name + '» حذف شود؟')) write('DELETE',device.id);
            };
            row.append(element('span',device.name),element('span',device.active ? 'فعال' : 'غیرفعال',
                device.active ? 'pill good' : 'pill bad'),change,remove);
            return row;
        }));
    } catch { $('error').textContent = 'خواندن دستگاه‌ها ممکن نشد. اتصال و جدول پایگاه داده را بررسی کنید.'; }
}
async function write(method,id,body) {
    $('save').disabled = true;
    try {
        await request(api + 'devices' + (id ? '/' + id : ''), {method,body,
            headers:{'X-Dashboard':'1','Content-Type':'application/json'}});
        reset();
        await devices();
    } catch (e) { $('error').textContent = e.message; }
    finally { $('save').disabled = false; }
}
$('edit').onsubmit = event => {
    event.preventDefault();
    write(editing ? 'PUT' : 'POST',editing,JSON.stringify({name:$('name').value,active:$('active').checked}));
};
function tab(catalog) {
    $('rules').hidden = true;
    $('corrections').setAttribute('aria-pressed', false);
    $('home').hidden = catalog;
    $('catalog').hidden = !catalog;
    $('devices').setAttribute('aria-pressed',catalog);
    $('monitor').setAttribute('aria-pressed',!catalog);
    if (catalog) devices();
}
$('monitor').onclick = () => tab(false);
$('devices').onclick = () => tab(true);

const introToggle = $('introEnabled');
function renderIntros(data) {
    introToggle.checked = data.enabled;
    introToggle.disabled = false;
    $('introState').textContent = data.enabled ? 'فعال برای تماس‌های بعدی' : 'غیرفعال';
    $('introList').replaceChildren(...data.items.map(item => {
        const part = element('div', item.text);
        if (item.ready) {
            const audio = document.createElement('audio');
            audio.controls = true;
            audio.preload = 'none';
            audio.src = api + 'intros/' + item.index;
            audio.setAttribute('aria-label', item.text);
            audio.onplay = () => {
                for (const other of $('introList').querySelectorAll('audio'))
                    if (other !== audio) other.pause();
            };
            part.append(audio);
        }
        return part;
    }));
}
introToggle.onchange = async () => {
    const enabled = introToggle.checked;
    introToggle.disabled = true;
    $('introState').textContent = enabled ? 'در حال آماده‌سازی صداها…' : 'در حال ذخیره…';
    try {
        const response = await request(api + 'intros', {method:'PUT',
            headers:{'X-Dashboard':'1','Content-Type':'application/json'}, body:JSON.stringify({enabled})});
        renderIntros(await response.json());
    } catch {
        introToggle.checked = !enabled;
        introToggle.disabled = false;
        $('introState').textContent = 'ذخیره انجام نشد. اتصال OpenAI و دسترسی به پوشهٔ صداها را بررسی کنید.';
    }
};
read('intros').then(renderIntros).catch(() => {
    $('introState').textContent = 'تنظیمات خوانده نشد. صفحه را تازه کنید.';
});

let ruleId = null;
const rulePath = 'corrections';
function ruleMessage(message, error = false) {
    $('ruleResult').className = error ? 'danger' : '';
    $('ruleResult').textContent = message;
}
function fillRule(rule = {}) {
    ruleId = rule.id || null;
    $('phrase').value = rule.heard || '';
    $('destination').value = rule.cityId || '';
    $('inSentences').checked = !!rule.inSentences;
    $('ruleTitle').textContent = ruleId ? 'ویرایش اصلاح' : 'اصلاح جدید';
    $('ruleCancel').textContent = ruleId ? 'انصراف' : 'پاک کردن';
    ruleMessage('');
}
async function loadRules() {
    const data = await read(rulePath);
    $('ruleStorage').textContent = data.persistent ? 'SQL Server متصل' : 'آزمایشی • با توقف برنامه پاک می‌شود';
    $('ruleStorage').className = data.persistent ? 'pill good' : 'pill bad';
    $('ruleList').replaceChildren(...data.items.map(rule => {
        const row = element('div','','row');
        const edit = element('button','ویرایش');
        const remove = element('button','حذف','danger');
        edit.onclick = () => { fillRule(rule); $('phrase').focus(); };
        remove.onclick = () => {
            if (confirm('اصلاح «' + rule.heard + '» حذف شود؟')) changeRule('DELETE',rule.id);
        };
        const city = Array.from($('destination').options).find(o => o.value === String(rule.cityId));
        row.append(element('span',rule.heard + ' ← ' + (city?.text || 'شهر نامعتبر')),
            element('small',rule.inSentences ? 'عبارت و جملهٔ معرفی' : 'کل عبارت'), edit, remove);
        return row;
    }));
    return data.items;
}
async function openRules(heard = '') {
    $('home').hidden = $('catalog').hidden = true;
    $('rules').hidden = false;
    for (const id of ['monitor','devices','corrections'])
        $(id).setAttribute('aria-pressed',id === 'corrections');
    window.scrollTo(0,0);
    $('ruleSave').disabled = true;
    $('ruleStorage').textContent = 'در حال اتصال…';
    $('ruleList').replaceChildren();
    fillRule({heard});
    try {
        const cities = await read('cities');
        $('destination').replaceChildren(new Option('انتخاب شهر',''),
            ...cities.map(c => new Option(c.cityName,c.cityId)));
        const rules = await loadRules();
        const existing = rules.find(r => r.heard === heard.trim());
        if (existing) fillRule(existing);
        $('ruleSave').disabled = false;
        if (heard) $('phrase').focus();
    } catch {
        $('ruleStorage').textContent = 'اتصال برقرار نشد';
        ruleMessage('اتصال به پایگاه داده و جدول CityCorrections را بررسی کنید.',true);
    }
}
async function changeRule(method,id,body) {
    $('ruleSave').disabled = true;
    try {
        await request(api + rulePath + (id ? '/' + id : ''), {method,body,
            headers:{'X-Dashboard':'1','Content-Type':'application/json'}});
        fillRule();
        await loadRules();
        ruleMessage(method === 'DELETE' ? 'اصلاح حذف شد.' : 'اصلاح برای پاسخ‌های بعدی ۶۲۰ ثبت شد.');
    } catch (e) { ruleMessage(e.message,true); }
    finally { $('ruleSave').disabled = false; }
}
$('ruleForm').onsubmit = event => {
    event.preventDefault();
    changeRule(ruleId ? 'PUT' : 'POST',ruleId,JSON.stringify({
        heard:$('phrase').value, cityId:Number($('destination').value), inSentences:$('inSentences').checked
    }));
};
$('ruleCancel').onclick = () => fillRule();
$('corrections').onclick = () => openRules();
