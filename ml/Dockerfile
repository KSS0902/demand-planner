FROM python:3.13-slim
# LightGBM needs this library, which the slim image leaves out.
RUN apt-get update && apt-get install -y --no-install-recommends libgomp1 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
# Copied first, so changing the code doesn't reinstall the packages.
COPY requirements-service.txt .
RUN pip install --no-cache-dir -r requirements-service.txt
COPY planner.py registry.py train.py service.py ./
RUN useradd --uid 1000 app
USER app
ENV HOST=0.0.0.0 PYTHONUNBUFFERED=1
CMD ["python", "service.py"]
