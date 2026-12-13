/* 移行ダッシュボード
   - このアプリ自身の /api/checks.ashx と、比較相手 (data-compare または ?compare=) の結果を取得して並べる。
   - 表示する値はすべて textContent で入れ、HTML としては解釈しない。 */
(function () {
    'use strict';

    var root = document.getElementById('dashboard');
    if (!root) {
        return;
    }

    var SVG_NS = 'http://www.w3.org/2000/svg';
    var EN = /^en\b/i.test(document.documentElement.lang || '');
    function t(ja, en) {
        return EN ? en : ja;
    }

    var KIND_ORDER = { local: 0, standard: 1, 'app-service': 1, 'managed-instance': 2, unknown: 3 };
    var KIND_NAME = {
        'managed-instance': 'App Service Managed Instance',
        standard: t('通常の App Service', 'Regular App Service'),
        'app-service': t('通常の App Service', 'Regular App Service'),
        local: t('ローカル開発環境', 'Local development'),
        unknown: t('環境情報を未取得', 'Environment info not available')
    };
    var STATUS_TEXT = EN
        ? { ok: 'Works', warn: 'Partly works', ng: 'Doesn\'t work', unknown: 'Not checked', loading: 'Checking…' }
        : { ok: '動作する', warn: '一部のみ動作', ng: '動作しない', unknown: '未確認', loading: '確認中…' };

    var envStrip = document.getElementById('env-strip');
    var arch = document.getElementById('arch');
    var matrix = document.getElementById('matrix');
    var updated = document.getElementById('updated');
    var rerun = document.getElementById('rerun');

    var localApi = root.getAttribute('data-api');
    var compareApi = resolveCompareUrl();

    function resolveCompareUrl() {
        var query = new URLSearchParams(window.location.search).get('compare');
        var value = query || root.getAttribute('data-compare') || '';
        if (!value) {
            return '';
        }

        if (!/^https?:\/\//i.test(value)) {
            return '';
        }

        return /checks\.ashx/i.test(value) ? value : value.replace(/\/+$/, '') + '/api/checks.ashx';
    }

    // ---------- DOM helpers ----------

    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) {
            node.className = className;
        }

        if (text !== undefined && text !== null) {
            node.textContent = String(text);
        }

        return node;
    }

    function svg(tag, attrs) {
        var node = document.createElementNS(SVG_NS, tag);
        Object.keys(attrs || {}).forEach(function (key) {
            node.setAttribute(key, attrs[key]);
        });
        return node;
    }

    function icon(kind) {
        var s = svg('svg', { viewBox: '0 0 16 16', 'aria-hidden': 'true' });
        var path;
        if (kind === 'ok') {
            path = svg('path', { d: 'M3 8.5l3.2 3.2L13 4.8', fill: 'none', stroke: 'currentColor', 'stroke-width': '2.4', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' });
        } else if (kind === 'ng') {
            path = svg('path', { d: 'M4 4l8 8M12 4l-8 8', fill: 'none', stroke: 'currentColor', 'stroke-width': '2.4', 'stroke-linecap': 'round' });
        } else {
            path = svg('path', { d: 'M8 3.5v5.5M8 12.2v.3', fill: 'none', stroke: 'currentColor', 'stroke-width': '2.4', 'stroke-linecap': 'round' });
        }

        s.appendChild(path);
        return s;
    }

    function chevron(color) {
        var s = svg('svg', { viewBox: '0 0 40 40', 'aria-hidden': 'true' });
        s.appendChild(svg('path', { d: 'M8 6h10l14 14-14 14H8l14-14z', fill: color || '#3fb950' }));
        return s;
    }

    function arrow() {
        var s = svg('svg', { viewBox: '0 0 26 16', 'aria-hidden': 'true' });
        s.appendChild(svg('path', { d: 'M1 8h20M15 2l7 6-7 6', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
        return s;
    }

    function clear(node) {
        while (node.firstChild) {
            node.removeChild(node.firstChild);
        }
    }

    function pill(status) {
        var p = el('span', 'pill pill-' + status);
        if (status !== 'loading') {
            p.appendChild(icon(status));
        }

        p.appendChild(document.createTextNode(STATUS_TEXT[status] || status));
        return p;
    }

    // ---------- data ----------

    function fetchReport(url) {
        var controller = new AbortController();
        var timer = setTimeout(function () { controller.abort(); }, 45000);
        return fetch(url, { cache: 'no-store', credentials: 'omit', signal: controller.signal }).then(function (response) {
            if (!response.ok) {
                throw new Error('HTTP ' + response.status + ' ' + response.statusText);
            }

            return response.json();
        }).finally(function () {
            clearTimeout(timer);
        });
    }

    function load(role, url) {
        return fetchReport(url).then(
            function (report) { return { role: role, url: url, report: report }; },
            function (error) { return { role: role, url: url, error: error && error.message ? error.message : String(error) }; });
    }

    function kindOf(env) {
        if (env.report && env.report.Hosting) {
            return env.report.Hosting.Kind;
        }

        return 'unknown';
    }

    function orderEnvs(envs) {
        envs.forEach(function (env) {
            env.kind = kindOf(env);
        });
        return envs.slice().sort(function (a, b) {
            return (KIND_ORDER[a.kind] || 0) - (KIND_ORDER[b.kind] || 0);
        });
    }

    function envTitle(env) {
        if (env.report && env.report.Hosting) {
            return env.report.Hosting.Label;
        }

        return KIND_NAME[env.kind] || t('比較先の環境', 'Comparison environment');
    }

    function evidenceLabel(env) {
        if (!env.report) return t('未確認', 'Not checked');
        return env.report.EvidenceLabel || t('実測', 'Live');
    }

    function renderEvidenceNotice(envs) {
        var fixture = envs.some(function (env) { return env.report && env.report.IsFixture; });
        var notice = document.getElementById('evidence-notice');
        notice.hidden = !fixture;
        notice.textContent = fixture ? t('画面確認用データです。Managed Instance の成功表示はサンプルで、実機の動作を証明するものではありません。', 'This is sample data for checking the layout. The Managed Instance results are samples and do not prove that it works on a real instance.') : '';
        if (fixture) {
            document.getElementById('evidence-description').textContent = t('比較画面のレイアウト確認用です。各カードのデータ種別を参照してください。この表示では実環境のチェックを実行していません。', 'For checking the comparison layout. See the data type on each card. No checks were run against a real environment for this view.');
        }
    }

    // ---------- environment cards ----------

    function renderEnvStrip(envs) {
        clear(envStrip);
        envStrip.classList.toggle('single', envs.length === 1);
        envs.forEach(function (env, index) {
            if (index > 0) {
                envStrip.appendChild(renderLink());
            }

            envStrip.appendChild(renderEnvCard(env));
        });
    }

    function renderLink() {
        var link = el('div', 'env-link');
        link.appendChild(el('span', 'pkg', 'app.zip'));
        var s = svg('svg', { viewBox: '0 0 60 24', 'aria-hidden': 'true' });
        s.appendChild(svg('path', { d: 'M2 12h52M46 5l8 7-8 7', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
        link.appendChild(s);
        link.appendChild(el('span', null, t('同じパッケージを配置', 'Same package deployed')));
        return link;
    }

    function renderEnvCard(env) {
        var card = el('article', 'env-card kind-' + env.kind);
        var header = el('header');
        header.appendChild(el('span', 'env-kind', KIND_NAME[env.kind] || env.kind));
        if (env.role === 'local') {
            header.appendChild(el('span', 'env-here', t('このページ', 'This page')));
        }

        card.appendChild(header);
        card.appendChild(el('h3', null, envTitle(env)));

        if (env.error) {
            var box = errorBox({ Type: t('比較先に接続できませんでした', 'Couldn\'t connect to the comparison target'), Message: env.error + '\n' + env.url });
            box.classList.add('env-error');
            card.appendChild(box);
            return card;
        }

        var report = env.report;
        card.appendChild(el('p', 'env-evidence', evidenceLabel(env) + t(' / 取得日時: ', ' / Captured at: ') + report.GeneratedAt));
        var ratio = report.Total ? report.OkCount / report.Total : 0;
        card.appendChild(ring(report.OkCount, report.Total, ratio));

        var side = el('div');
        side.appendChild(el('p', 'env-caption', checksText(report.OkCount, report.Total)));
        var facts = el('dl', 'env-facts');
        var h = report.Hosting;
        addFact(facts, t('ホスト名', 'Host name'), h.ComputerName);
        addFact(facts, 'OS', h.OperatingSystem);
        addFact(facts, '.NET Framework', h.NetFramework);
        if (h.SiteName) {
            addFact(facts, t('サイト', 'Site'), h.SiteName + (h.Region ? ' (' + h.Region + ')' : ''));
        }

        if (h.InstanceId) {
            addFact(facts, t('インスタンス', 'Instance'), h.InstanceId);
        }

        side.appendChild(facts);
        card.appendChild(side);
        return card;
    }

    function checksText(ok, total) {
        return EN ? ok + ' of ' + total + ' checks work' : total + ' 項目中 ' + ok + ' 項目が動作';
    }

    function ring(ok, total, ratio) {
        var wrap = el('div', 'env-ring');
        var r = 48;
        var c = 2 * Math.PI * r;
        var s = svg('svg', { viewBox: '0 0 116 116', role: 'img', 'aria-label': checksText(ok, total) });
        s.appendChild(svg('circle', { class: 'track', cx: '58', cy: '58', r: String(r) }));
        var color = ratio >= 0.999 ? '#3fb950' : ratio >= 0.5 ? '#e3b341' : '#f85149';
        var value = svg('circle', {
            class: 'value', cx: '58', cy: '58', r: String(r), stroke: color,
            'stroke-dasharray': c.toFixed(2), 'stroke-dashoffset': c.toFixed(2)
        });
        s.appendChild(value);
        wrap.appendChild(s);
        var score = el('div', 'score');
        score.appendChild(el('strong', null, ok));
        score.appendChild(el('span', null, '/ ' + total));
        wrap.appendChild(score);
        requestAnimationFrame(function () {
            requestAnimationFrame(function () {
                value.setAttribute('stroke-dashoffset', (c * (1 - ratio)).toFixed(2));
            });
        });
        return wrap;
    }

    function addFact(dl, label, value, mono) {
        if (value === undefined || value === null || value === '') {
            return;
        }

        dl.appendChild(el('dt', null, label));
        dl.appendChild(el('dd', mono ? 'mono' : null, value));
    }

    // ---------- architecture ----------

    var ARCH_ROWS = [
        {
            source: ['Azure Blob Storage', 'install-scripts.zip (Install.ps1 / MSI / COM DLL)'],
            feature: EN ? ['Configuration script', 'Runs with admin rights when an instance starts'] : ['構成スクリプト', 'インスタンス起動時に管理者権限で実行'],
            targets: [
                ['tool', 'Program Files\\Fabrikam\\ReportWriter\\frwcli.exe'],
                ['com', t('COM 登録: ', 'COM registration: ') + 'ContosoLegacy.TaxCalculator'],
                ['msmq', 'MSMQ + .\\private$\\contoso-invoice-events'],
                ['setup', 'C:\\ContosoSetup\\setup-status.json']
            ]
        },
        {
            source: ['Azure Key Vault', t('シークレット (社名、登録番号、接続文字列、ライセンス キー)', 'Secrets (company name, registration No., connection string, license key)')],
            feature: EN ? ['Registry adapter', 'Writes secret values to HKLM'] : ['レジストリ アダプター', 'シークレットの値を HKLM に書き込む'],
            targets: [
                ['registry', 'HKLM\\SOFTWARE\\Contoso\\InvoiceSystem'],
                ['tool', 'HKLM\\SOFTWARE\\Fabrikam\\ReportWriter\\LicenseKey']
            ]
        },
        {
            source: ['Azure Files', t('ファイル共有 (接続文字列は Key Vault)', 'File share (connection string in Key Vault)')],
            feature: EN ? ['Storage mount', 'Mapped as drive letter Z:'] : ['ストレージ マウント', 'ドライブ文字 Z: として割り当て'],
            targets: [
                ['drive', 'Z:\\Invoices']
            ]
        }
    ];

    function renderArch(envs) {
        clear(arch);
        var target = envs.filter(function (e) { return e.kind === 'managed-instance' && e.report; })[0];
        var statuses = {};
        if (target) {
            target.report.Checks.forEach(function (c) { statuses[c.Id] = c.Status; });
        }

        (EN ? ['Azure resources', '', 'Managed Instance plan settings', '', 'Inside the instance (Windows Server)'] : ['Azure のリソース', '', 'Managed Instance プランの設定', '', 'インスタンス内 (Windows Server)']).forEach(function (title) {
            arch.appendChild(el('div', 'arch-colhead', title));
        });

        ARCH_ROWS.forEach(function (row, index) {
            var temporary = index === 2 && target && target.report.Hosting.StorageMountType === 'LocalStorage';
            arch.appendChild(node('arch-node', temporary ? (EN ? ['Local temporary storage', 'Not shared / not kept after restart'] : ['ローカル一時ストレージ', '共有なし / 再起動後の保持なし']) : row.source));
            arch.appendChild(arrowCell());
            arch.appendChild(node('arch-node feature', row.feature));
            arch.appendChild(arrowCell());
            var list = el('div', 'arch-targets');
            row.targets.forEach(function (t) {
                var item = el('div', 'arch-target');
                item.appendChild(el('span', 'dot ' + (statuses[t[0]] || '')));
                item.appendChild(el('code', null, t[1]));
                list.appendChild(item);
            });
            arch.appendChild(list);
        });

        var foot = el('p', 'arch-foot');
        if (EN) {
            foot.textContent = target
                ? '● shows the results from "' + envTitle(target) + '" (' + evidenceLabel(target) + '). The plan\'s managed identity is used to access Blob Storage and Key Vault.'
                : 'No Managed Instance results yet. The diagram describes the configuration and does not indicate success. The plan\'s managed identity is used to access Blob Storage and Key Vault.';
        } else {
            foot.textContent = target
                ? '● は「' + envTitle(target) + '」の結果 (' + evidenceLabel(target) + ') です。Blob と Key Vault にはプランのマネージド ID でアクセスします。'
                : 'Managed Instance の実行結果は未取得です。図は構成の説明であり、成功を示すものではありません。Blob と Key Vault にはプランのマネージド ID でアクセスします。';
        }
        arch.appendChild(foot);
    }

    function node(className, texts) {
        var n = el('div', className);
        n.appendChild(el('strong', null, texts[0]));
        n.appendChild(el('span', null, texts[1]));
        return n;
    }

    function arrowCell() {
        var a = el('div', 'arch-arrow');
        a.appendChild(arrow());
        return a;
    }

    // ---------- matrix ----------

    function checkDefinitions(envs) {
        var source = envs.filter(function (e) { return e.report; })[0];
        return source ? source.report.Checks : [];
    }

    function renderMatrix(envs) {
        clear(matrix);
        checkDefinitions(envs).forEach(function (definition, index) {
            var row = el('article', 'check-row');
            row.style.animationDelay = (index * 60) + 'ms';
            row.appendChild(renderHead(definition, index));

            var cells = el('div', 'check-cells' + (envs.length === 1 ? ' single' : ''));
            envs.forEach(function (env, envIndex) {
                var cell = renderCell(env, definition.Id);
                cell.style.animationDelay = (index * 60 + envIndex * 120 + 150) + 'ms';
                cells.appendChild(cell);
            });
            row.appendChild(cells);
            matrix.appendChild(row);
        });
    }

    function renderHead(definition, index) {
        var head = el('div', 'check-head');
        head.appendChild(el('span', 'check-num', (index < 9 ? '0' : '') + (index + 1)));

        var legacy = el('div', 'check-legacy');
        legacy.appendChild(el('span', 'label', t('オンプレミスでの前提', 'On-premises prerequisite')));
        legacy.appendChild(el('h3', null, definition.Legacy));
        legacy.appendChild(el('p', null, definition.LegacyDetail));
        head.appendChild(legacy);

        var arrowWrap = el('span', 'check-arrow');
        arrowWrap.appendChild(chevron());
        head.appendChild(arrowWrap);

        var feature = el('div', 'check-feature');
        feature.appendChild(el('span', 'label', t('移行先で使う機能', 'Feature used after migration')));
        feature.appendChild(el('h3', null, definition.Feature));
        feature.appendChild(el('p', null, definition.FeatureDetail));
        head.appendChild(feature);
        return head;
    }

    function renderCell(env, id) {
        var cell = el('div', 'cell');
        var head = el('div', 'cell-head');
        head.appendChild(el('span', 'cell-env', KIND_NAME[env.kind] || envTitle(env)));
        head.appendChild(el('span', 'cell-evidence', evidenceLabel(env)));

        if (env.error) {
            cell.classList.add('status-unknown');
            head.appendChild(pill('unknown'));
            cell.appendChild(head);
            cell.appendChild(el('p', 'cell-summary', t('結果を取得できませんでした。依存先の成否は未確認です。', 'Couldn\'t get the results. Whether the dependencies work is unknown.')));
            return cell;
        }

        var check = env.report.Checks.filter(function (c) { return c.Id === id; })[0];
        if (!check) {
            cell.classList.add('status-warn');
            head.appendChild(pill('warn'));
            cell.appendChild(head);
            cell.appendChild(el('p', 'cell-summary', t('この環境のアプリはこの項目に対応していません。', 'The app in this environment doesn\'t support this check.')));
            return cell;
        }

        cell.classList.add('status-' + check.Status);
        head.appendChild(pill(check.Status));
        head.appendChild(el('span', 'cell-ms', check.ElapsedMs + ' ms'));
        cell.appendChild(head);
        cell.appendChild(el('p', 'cell-summary', check.Summary));

        if (check.Error) {
            cell.appendChild(errorBox(check.Error));
        }

        if (check.Facts && check.Facts.length) {
            var facts = el('dl', 'facts');
            check.Facts.forEach(function (f) { addFact(facts, f.Label, f.Value, f.Mono); });
            cell.appendChild(facts);
        }

        if (check.Gauge) {
            cell.appendChild(gauge(check.Gauge));
        }

        if ((check.Items && check.Items.length) || check.Console) {
            var details = el('details', 'evidence');
            details.open = check.Status !== 'ng';
            details.appendChild(el('summary', null, t('実行結果の詳細', 'Execution details')));
            if (check.Items && check.Items.length) {
                details.appendChild(el('div', 'items-title', check.ItemsTitle));
                details.appendChild(items(check.Items));
            }

            if (check.Console) {
                details.appendChild(el('div', 'console-title', check.ConsoleTitle));
                details.appendChild(el('pre', 'console', check.Console));
            }

            cell.appendChild(details);
        }

        return cell;
    }

    function errorBox(error) {
        var box = el('div', 'error-box');
        box.appendChild(el('div', 'etype', error.Type));
        box.appendChild(el('div', 'emsg', error.Message));
        if (error.HResult) {
            box.appendChild(el('div', 'ehr', 'HRESULT ' + error.HResult));
        }

        return box;
    }

    function gauge(g) {
        var wrap = el('div', 'gauge');
        var label = el('div', 'gauge-label');
        label.appendChild(el('span', null, g.Label));
        label.appendChild(el('span', null, g.Text));
        wrap.appendChild(label);
        var bar = el('div', 'gauge-bar');
        var fill = el('span');
        fill.style.width = '0%';
        bar.appendChild(fill);
        wrap.appendChild(bar);
        requestAnimationFrame(function () {
            requestAnimationFrame(function () {
                fill.style.width = Math.max(0, Math.min(1, g.Ratio)) * 100 + '%';
            });
        });
        return wrap;
    }

    function badgeClass(badge) {
        switch (badge) {
            case 'Key Vault': return 'b-keyvault';
            case '構成スクリプト':
            case 'Config script': return 'b-script';
            case 'Succeeded': return 'b-succeeded';
            case 'Skipped': return 'b-skipped';
            case 'Failed': return 'b-failed';
            default: return '';
        }
    }

    function items(list) {
        var ul = el('ul', 'items');
        list.forEach(function (item) {
            var li = el('li');
            li.appendChild(el('span', 'it-title', item.Title));
            if (item.Badge) {
                li.appendChild(el('span', 'it-badge ' + badgeClass(item.Badge), item.Badge));
            }

            if (item.Subtitle) {
                li.appendChild(el('span', 'it-sub', item.Subtitle));
            }

            if (item.Meta) {
                li.appendChild(el('span', 'it-meta', item.Meta));
            }

            ul.appendChild(li);
        });
        return ul;
    }

    // ---------- loading ----------

    function renderLoading() {
        clear(envStrip);
        clear(matrix);
        var count = compareApi ? 2 : 1;
        envStrip.classList.toggle('single', count === 1);
        for (var i = 0; i < count; i++) {
            if (i > 0) {
                envStrip.appendChild(renderLink());
            }

            var card = el('article', 'env-card');
            var body = el('div');
            body.style.gridColumn = '1 / -1';
            body.appendChild(el('div', 'skeleton w60'));
            body.appendChild(el('div', 'skeleton w80'));
            body.appendChild(el('div', 'skeleton w60'));
            card.appendChild(body);
            envStrip.appendChild(card);
        }

        var row = el('div', 'check-row');
        var cell = el('div', 'cell status-loading');
        var head = el('div', 'cell-head');
        head.appendChild(pill('loading'));
        cell.appendChild(head);
        cell.appendChild(el('p', 'cell-summary', t('両方の環境で依存先のチェックを実行しています…', 'Running dependency checks in both environments…')));
        cell.appendChild(el('div', 'skeleton w80'));
        cell.appendChild(el('div', 'skeleton w60'));
        row.appendChild(cell);
        matrix.appendChild(row);
    }

    function run() {
        rerun.disabled = true;
        updated.textContent = '';
        renderLoading();
        var tasks = [load('local', localApi)];
        if (compareApi) {
            tasks.push(load('remote', compareApi));
        }

        Promise.all(tasks).then(function (results) {
            var envs = orderEnvs(results);
            renderEvidenceNotice(envs);
            renderEnvStrip(envs);
            renderArch(envs);
            renderMatrix(envs);
            var now = new Date();
            updated.textContent = EN
                ? 'Updated: ' + now.toLocaleString('en-US') + (compareApi ? '' : '  (No comparison target: showing this environment only)')
                : '画面更新: ' + now.toLocaleString('ja-JP') + (compareApi ? '' : '  (比較先未設定: この環境の結果のみ表示)');
        }).catch(function (error) {
            clear(matrix);
            matrix.appendChild(errorBox({ Type: t('ダッシュボードの表示に失敗しました', 'Failed to render the dashboard'), Message: String(error) }));
        }).then(function () {
            rerun.disabled = false;
        });
    }

    rerun.addEventListener('click', run);
    run();
})();
