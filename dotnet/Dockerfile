# syntax=docker/dockerfile:1
# Một Dockerfile cho mọi service — chọn project bằng build-arg:
#   docker build --build-arg PROJECT=src/Services/Crm/Omini.Crm/Omini.Crm.csproj -t omini-crm/crm .
# (docker-compose.yml đã khai báo sẵn cho từng service)

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
# khôi phục gói trước (tận dụng cache layer khi chỉ sửa mã)
COPY Directory.Build.props OminiCrm.sln ./
COPY src/Shared/Omini.Shared/Omini.Shared.csproj src/Shared/Omini.Shared/
COPY src/Shared/Omini.Conversations/Omini.Conversations.csproj src/Shared/Omini.Conversations/
COPY ${PROJECT} ${PROJECT}
RUN dotnet restore "${PROJECT}"
COPY src/ src/
RUN dotnet publish "${PROJECT}" -c Release --no-restore -o /app /p:UseAppHost=false \
 && basename "${PROJECT}" .csproj | sed 's/$/.dll/' > /app/.entry

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# curl: healthcheck; tzdata: giờ Việt Nam trong log
RUN apt-get update && apt-get install -y --no-install-recommends curl tzdata \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /data/uploads /var/log/omini && chown -R app:app /data /var/log/omini
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    TZ=Asia/Ho_Chi_Minh \
    LOG_DIR=/var/log/omini \
    UPLOAD_DIR=/data/uploads
USER app
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"/app/$(cat /app/.entry)\""]
