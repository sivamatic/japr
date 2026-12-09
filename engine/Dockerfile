# Japr dictation engine. Multi-arch (linux/amd64, linux/arm64). Build from the repo root:
#   docker build -f engine/Dockerfile -t japr-engine .
FROM python:3.12-slim
WORKDIR /app
COPY engine/pyproject.toml engine/README.md engine/
COPY engine/dictation_engine engine/dictation_engine
COPY prompts prompts
# Editable install keeps the package next to prompts/, where config.py looks for them.
RUN pip install --no-cache-dir -e ./engine
RUN useradd -m -u 10001 japr && mkdir -p /data && chown japr /data
USER japr
ENV ENGINE_DATA_DIR=/data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s CMD python -c "import urllib.request;urllib.request.urlopen('http://127.0.0.1:8080/health')"
ENTRYPOINT ["dictation-engine"]
CMD ["--host", "0.0.0.0", "--port", "8080"]
