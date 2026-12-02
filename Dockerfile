# ResumeSiteBuilder 的 Docker 映像檔
# 多階段建置：第 1 階段用 SDK 編譯，第 2 階段只放執行需要的東西，映像檔比較小
# 個資（input/、data/）不會打包進映像檔：執行時用資料夾掛載（見 docker-compose.yml）

# ── 第 1 階段：編譯 ─────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
# 先只複製專案檔並還原套件：程式碼改了、套件沒改時，這一層可以直接用快取
COPY ResumeSiteBuilder.csproj ./
RUN dotnet restore ResumeSiteBuilder.csproj
COPY . .
RUN dotnet publish ResumeSiteBuilder.csproj -c Release -o /app --no-restore

# ── 第 2 階段：執行 ─────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:8.0
# Chromium：產生 PDF、檢查 AI 設計的版型；Noto CJK：讓 PDF 的中文不會變成方框
RUN apt-get update \
 && apt-get install -y --no-install-recommends chromium fonts-noto-cjk \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app ./
RUN mkdir -p input data output \
 && chown -R "$APP_UID" input data output Templates

# 不用 root 執行（官方映像檔內建的 app 使用者）
USER $APP_UID
# 容器裡沒有桌面，不要嘗試自動開瀏覽器
ENV RSB_NO_BROWSER=1
EXPOSE 5080

ENTRYPOINT ["dotnet", "ResumeSiteBuilder.dll"]
# 預設啟動後台；要做別的事就在 docker compose run 後面接參數（見 README）
CMD ["--admin", "--lan"]
