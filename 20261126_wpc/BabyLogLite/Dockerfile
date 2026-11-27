ARG BASE_IMAGE=mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled
FROM ${BASE_IMAGE}
ARG PUBLISH_DIR=.artifacts/publish/2.0.0
WORKDIR /app
COPY ${PUBLISH_DIR}/ ./
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    DatabasePath=/tmp/babylog-lite.db
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "BabyLogLite.Api.dll"]
