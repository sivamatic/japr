# Japr speech-to-text: Parakeet TDT 0.6B v3 int8 on CPU. Multi-arch (linux/amd64, linux/arm64).
# The model (670 MB, hash-checked) downloads on first start into /models; mount a volume to keep it.
FROM python:3.12-slim
WORKDIR /app
COPY stt/requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY stt/japr_stt.py .
RUN useradd -m -u 10001 japr && mkdir -p /models && chown japr /models
USER japr
ENV STT_MODEL_DIR=/models/parakeet-tdt-0.6b-v3-int8
EXPOSE 8000
HEALTHCHECK --interval=30s --timeout=5s --start-period=600s CMD python -c "import urllib.request;urllib.request.urlopen('http://127.0.0.1:8000/health')"
CMD ["python", "japr_stt.py", "serve"]
