FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ ./src/
RUN dotnet publish src/JobPortal.Api/JobPortal.Api.csproj -c Release -o /out
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
RUN mkdir -p /var/lib/jobportal/resumes && chown app:app /var/lib/jobportal/resumes && chmod 700 /var/lib/jobportal/resumes
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet","JobPortal.Api.dll"]


