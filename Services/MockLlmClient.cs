namespace ResumeSiteBuilder.Services;

/// <summary>
/// 不呼叫任何外部 API 的假用戶端，回傳與 input/resume.md 對應的範例 JSON，用來預覽版型與測試流程。
/// retryDemo = true 時，第一次會故意回傳不合格的輸出，展示自我修正重試迴圈。
/// </summary>
public sealed class MockLlmClient(bool retryDemo) : ILlmClient
{
    private int _calls;

    public string DisplayName => retryDemo ? "Mock（內建範例資料，模擬一次失敗）" : "Mock（內建範例資料，未呼叫任何 API）";

    private int _designCalls;

    public async Task<LlmResponse> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages,
        LlmRequestOptions? options = null, CancellationToken ct = default)
    {
        await Task.Delay(200, ct);
        if (options is { JsonOutput: false })
        {
            // 設計版型模式：回傳內建的示範版型（retryDemo 時第一次故意缺少資料區塊）
            var d = Interlocked.Increment(ref _designCalls);
            return new LlmResponse(retryDemo && d == 1 ? BrokenTemplate : MockTemplate, Truncated: false);
        }
        var call = Interlocked.Increment(ref _calls);
        if (retryDemo && call == 1)
            return new LlmResponse(BrokenResponse, Truncated: false);
        return new LlmResponse(SampleJson, Truncated: false);
    }

    private const string BrokenTemplate = """
    這是依照參考範本設計的版型：
    <!DOCTYPE html><html><head><title>{{PAGE_TITLE}}</title></head><body><h1>{{NAME}}</h1></body></html>
    """;

    /// <summary>Mock 用的示範版型（不代表任何參考範本，只用來測試設計 → 驗證 → 輸出的流程）。</summary>
    private const string MockTemplate = """
    <!DOCTYPE html>
    <html lang="zh-Hant">
    <head>
    <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
    <title>{{PAGE_TITLE}}</title><meta name="description" content="{{META_DESCRIPTION}}">
    <script>try{if(localStorage.getItem('theme')==='dark')document.documentElement.classList.add('dark')}catch(e){}</script>
    <style>
    :root{--bg:#f7f5ef;--fg:#222;--card:#fff;--accent:#b4572e;--line:#e4ded0}
    html.dark{--bg:#181715;--fg:#eee;--card:#23211e;--accent:#f0915f;--line:#3a3631}
    *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:16px/1.7 system-ui,"Microsoft JhengHei",sans-serif}
    .wrap{max-width:880px;margin:0 auto;padding:32px 20px}header{display:flex;justify-content:space-between;align-items:center;gap:12px}
    h1{font-size:40px;margin:0}h2{border-bottom:2px solid var(--accent);padding-bottom:4px;margin-top:40px}
    .card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:18px;margin:12px 0}
    .tag{display:inline-block;border:1px solid var(--accent);color:var(--accent);border-radius:99px;padding:0 10px;margin:2px;font-size:13px;background:none;cursor:pointer}
    .tag.on{background:var(--accent);color:#fff}button.theme{border:1px solid var(--line);background:var(--card);color:var(--fg);border-radius:8px;padding:6px 10px;cursor:pointer}
    img.photo{width:120px;border-radius:50%}a{color:var(--accent)}
    </style>
    </head>
    <body data-photo="{{PHOTO_URL}}">
    <div class="wrap">
      <header><div><h1 id="name"></h1><div id="title"></div></div><button class="theme" id="theme">深色 / 淺色</button></header>
      <p id="photo"></p><p id="summary"></p>
      <section id="s-skills"><h2>技能</h2><div id="skills"></div></section>
      <section id="s-projects"><h2>專案</h2><div id="filters"></div><p id="count"></p><div id="projects"></div></section>
      <section id="s-exp"><h2>經歷</h2><div id="exp"></div></section>
      <section id="s-edu"><h2>學歷</h2><div id="edu"></div></section>
      <section id="s-links"><h2>聯絡</h2><ul id="links"></ul></section>
      <p style="opacity:.6;font-size:13px">最後更新：{{GENERATED_AT}}</p>
    </div>
    <script id="profile-data" type="application/json">{{PROFILE_JSON}}</script>
    <script>
    (function(){
      var d=JSON.parse(document.getElementById('profile-data').textContent),b=d.basics||{};
      function el(t,c,txt){var e=document.createElement(t);if(c)e.className=c;if(txt!=null)e.textContent=txt;return e}
      function A(a){return Array.isArray(a)?a:[]}
      function safe(u){try{var x=new URL(u);return['http:','https:','mailto:'].indexOf(x.protocol)>=0?x.href:null}catch(e){return null}}
      document.getElementById('name').textContent=b.name||'';document.getElementById('title').textContent=b.title||'';
      document.getElementById('summary').textContent=b.summary||'';
      var ph=document.body.getAttribute('data-photo');if(ph){var im=el('img','photo');im.src=ph;im.alt=b.name||'';document.getElementById('photo').append(im)}
      A(d.skillCategories).forEach(function(c){var p=el('div','card');p.append(el('b',null,c.category),el('div',null,A(c.skills).join('、')));document.getElementById('skills').append(p)});
      var sel=new Set(),tags=[];A(d.projects).forEach(function(p){A(p.techStack).forEach(function(t){if(tags.indexOf(t)<0)tags.push(t)})});
      function draw(){
        var f=document.getElementById('filters');f.replaceChildren();
        tags.forEach(function(t){var x=el('button','tag'+(sel.has(t)?' on':''),t);x.type='button';x.onclick=function(){sel.has(t)?sel.delete(t):sel.add(t);draw()};f.append(x)});
        var list=document.getElementById('projects');list.replaceChildren();
        var vis=A(d.projects).filter(function(p){return!sel.size||A(p.techStack).some(function(t){return sel.has(t)})});
        document.getElementById('count').textContent='顯示 '+vis.length+' / '+A(d.projects).length+' 個專案';
        vis.forEach(function(p){var c=el('div','card');c.append(el('h3',null,p.name),el('p',null,p.background));
          var ul=el('ul');A(p.achievements).forEach(function(a){ul.append(el('li',null,a))});c.append(ul,el('small',null,A(p.techStack).join(' · ')));list.append(c)});
      }
      draw();
      A(d.experience).forEach(function(x){var c=el('div','card');c.append(el('b',null,x.title+' @ '+x.company),el('div',null,x.period));var ul=el('ul');A(x.highlights).forEach(function(h){ul.append(el('li',null,h))});c.append(ul);document.getElementById('exp').append(c)});
      A(d.education).forEach(function(e){document.getElementById('edu').append(el('div','card',[e.school,e.degree,e.major,e.period].filter(Boolean).join(' · ')))});
      A(d.links).forEach(function(l){var h=safe(l.url);if(!h)return;var li=el('li'),a=el('a',null,l.label||h);a.href=h;if(h.indexOf('mailto:'))a.target='_blank',a.rel='noopener noreferrer';li.append(a);document.getElementById('links').append(li)});
      [['s-skills',d.skillCategories],['s-projects',d.projects],['s-exp',d.experience],['s-edu',d.education],['s-links',d.links]].forEach(function(s){if(!A(s[1]).length)document.getElementById(s[0]).style.display='none'});
      document.getElementById('theme').onclick=function(){var dk=document.documentElement.classList.toggle('dark');try{localStorage.setItem('theme',dk?'dark':'light')}catch(e){}};
    })();
    </script>
    </body>
    </html>
    """;

    private const string BrokenResponse = """
    好的！以下是整理後的履歷 JSON：
    ```json
    { "basics": { "name": "", "title": "資深後端工程師" }, "skillCategories": [], "projects": [ { "name": "電商訂單平台微服務化", "techStack": [] } ] }
    ```
    """;

    public const string SampleJson = """
    {
      "basics": {
        "name": "王小明",
        "title": "資深後端工程師 / Tech Lead",
        "tagline": "用 .NET 與雲原生架構，打造撐得住流量高峰的系統",
        "summary": "8 年軟體開發經驗，專精 .NET 後端、分散式系統與雲端架構。曾主導電商平台從單體拆分為微服務，讓尖峰吞吐量提升 8 倍；近兩年投入企業內部 LLM 應用，建立兼顧資安的 RAG 知識庫。重視可觀測性與工程文化，帶領團隊把「每週部署一次」變成「每天部署多次」。",
        "location": "台北市",
        "email": "xiaoming.wang@example.com",
        "yearsOfExperience": 8,
        "languages": ["中文（母語）", "英文（TOEIC 905，可英文技術簡報）"]
      },
      "skillCategories": [
        { "category": "程式語言", "skills": ["C#", "TypeScript", "Python", "Go", "SQL"] },
        { "category": "後端與框架", "skills": ["ASP.NET Core", ".NET 8", "gRPC", "Entity Framework Core", "Dapper", "MassTransit", "SignalR"] },
        { "category": "前端", "skills": ["React", "Next.js", "Tailwind CSS"] },
        { "category": "資料庫與訊息佇列", "skills": ["PostgreSQL", "SQL Server", "Redis", "RabbitMQ", "Kafka", "Elasticsearch"] },
        { "category": "雲端與 DevOps", "skills": ["Azure", "AWS", "Docker", "Kubernetes", "Terraform", "GitHub Actions", "Argo CD", "OpenTelemetry", "Grafana"] },
        { "category": "AI 與資料", "skills": ["Claude API", "Azure OpenAI", "Ollama", "Semantic Kernel", "RAG", "pgvector"] }
      ],
      "projects": [
        {
          "name": "電商訂單平台微服務化",
          "role": "架構負責人",
          "period": "2021/06 – 2022/12",
          "background": "原單體電商系統在大促期間頻繁當機，一次部署需 2 小時且必須停機，嚴重限制業務活動節奏。",
          "architecture": "以 DDD 切分 12 個 ASP.NET Core 微服務；RabbitMQ + MassTransit 事件驅動並以 Saga 管理訂單流程；PostgreSQL 依領域分庫、Redis 快取熱門商品；部署於 AKS（Helm），以 OpenTelemetry + Grafana 建立全鏈路追蹤。",
          "techStack": [".NET 8", "ASP.NET Core", "RabbitMQ", "MassTransit", "PostgreSQL", "Redis", "Kubernetes", "Azure", "OpenTelemetry"],
          "achievements": [
            "尖峰吞吐量由 800 TPS 提升至 6,500 TPS（約 8 倍）",
            "API p95 延遲由 1.2 秒降至 180 毫秒",
            "部署時間由 2 小時縮短為 12 分鐘，每週部署次數由 1 次增加到 25 次",
            "連續兩年雙 11 大促零停機"
          ],
          "link": ""
        },
        {
          "name": "即時物流追蹤系統",
          "role": "後端開發 / 技術負責人",
          "period": "2023/02 – 2023/09",
          "background": "客戶無法即時得知包裹位置，客服每天需處理大量「貨到哪了」的查詢電話。",
          "architecture": "Go 撰寫高併發 GPS 事件接收服務寫入 Kafka；串流處理後以 Redis GEO 儲存最新位置；ASP.NET Core SignalR 推播至 React 前端地圖，歷史軌跡落地 Elasticsearch。",
          "techStack": ["Go", "Kafka", "Redis", "SignalR", "React", "Elasticsearch", "Kubernetes"],
          "achievements": [
            "每日穩定處理 3,000 萬筆 GPS 事件",
            "位置更新端到端延遲低於 2 秒",
            "客服查詢電話量減少 40%"
          ],
          "link": ""
        },
        {
          "name": "企業內部 RAG 知識庫助理",
          "role": "專案發起人 / 全端開發",
          "period": "2024/01 – 至今",
          "background": "內部規範與技術文件散落在 Wiki、SharePoint 與共用磁碟，新人上手慢；且機敏文件不能上傳到公有雲模型。",
          "architecture": ".NET 8 + Semantic Kernel 建構 RAG 管線，文件切塊後以 pgvector 儲存向量；依文件機敏等級做雙模型路由：一般文件使用 Claude API，機敏文件走地端 Ollama；整合 Azure AD SSO 與文件層級權限過濾。",
          "techStack": [".NET 8", "Semantic Kernel", "Claude API", "Ollama", "pgvector", "PostgreSQL", "React", "Azure"],
          "achievements": [
            "收錄 1.2 萬份內部文件，每月 600+ 位同仁使用",
            "新人 onboarding 時間縮短 30%",
            "估計每月節省約 400 小時的資料查找時間",
            "人工抽樣評估回答引用正確率達 92%"
          ],
          "link": "https://github.com/example-dev/rag-assistant-demo"
        },
        {
          "name": "CI/CD 與基礎設施即程式碼",
          "role": "DevOps 推動者",
          "period": "2022/03 – 2022/10",
          "background": "測試與正式環境由人工建置，設定不一致導致上線事故頻繁，新環境建置需 3 天。",
          "architecture": "Terraform 模組化管理 Azure 資源；GitHub Actions 建置、單元測試與 Trivy 映像檔弱點掃描；Argo CD 以 GitOps 方式同步 Kubernetes 部署。",
          "techStack": ["Terraform", "GitHub Actions", "Argo CD", "Kubernetes", "Azure", "Docker"],
          "achievements": [
            "新環境建置時間由 3 天縮短為 40 分鐘",
            "因環境設定錯誤造成的上線事故降為 0",
            "透過資源右調與排程關機，雲端成本降低 28%"
          ],
          "link": ""
        }
      ],
      "experience": [
        {
          "company": "雲橋科技股份有限公司",
          "title": "資深後端工程師 / Tech Lead",
          "period": "2021/03 – 至今",
          "location": "台北市",
          "summary": "帶領 6 人後端團隊，負責電商與物流平台的架構設計與交付。",
          "highlights": [
            "主導單體系統拆分為 12 個微服務，支撐年營收成長 3 倍的流量",
            "建立 SLO 與 on-call 制度，平均修復時間（MTTR）由 4 小時降至 35 分鐘",
            "推動 Code Review 與技術分享文化，每月舉辦內部技術讀書會"
          ],
          "techStack": [".NET 8", "Azure", "Kubernetes", "PostgreSQL", "RabbitMQ"]
        },
        {
          "company": "星點數位有限公司",
          "title": "後端工程師",
          "period": "2017/07 – 2021/02",
          "location": "新竹市",
          "summary": "負責會員、金流與報表系統的開發與維運。",
          "highlights": [
            "重構金流對帳流程，每日對帳作業由 3 小時縮短為 10 分鐘",
            "導入 Redis 快取與 SQL 索引優化，會員查詢 API 回應時間降低 70%",
            "撰寫自動化測試，核心模組覆蓋率由 20% 提升至 75%"
          ],
          "techStack": ["C#", "ASP.NET MVC", "SQL Server", "Redis"]
        }
      ],
      "education": [
        { "school": "範例科技大學", "degree": "碩士", "major": "資訊工程研究所", "period": "2015 – 2017", "notes": "論文：分散式快取一致性策略之研究" },
        { "school": "範例科技大學", "degree": "學士", "major": "資訊工程學系", "period": "2011 – 2015", "notes": "" }
      ],
      "links": [
        { "type": "github", "label": "GitHub", "url": "https://github.com/example-dev" },
        { "type": "linkedin", "label": "LinkedIn", "url": "https://www.linkedin.com/in/example-dev" },
        { "type": "blog", "label": "技術部落格", "url": "https://blog.example.dev" },
        { "type": "email", "label": "Email", "url": "mailto:xiaoming.wang@example.com" }
      ]
    }
    """;
}
