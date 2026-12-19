# Локальний аналіз SmartPhotoHub (CPU)

Це локальний режим із реальним інференсом, а не виклик Azure AI Vision. Опис англійською генерує **ViT–GPT2**, а теги з оцінками впевненості дає **YOLOX-Nano**. Потрібні Python 3.12 і CPU-сумісні бінарні колеса ONNX Runtime. З кореня репозиторію:

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install -r local-vision/requirements.txt
python local-vision/service.py --setup
python local-vision/service.py --serve
```

У Bash активуйте середовище командою `source .venv/bin/activate`. Перший запуск `--setup` завантажує приблизно **238 МіБ** ваг та метаданих із версіями й перевіркою SHA-256. Кеш за замовчуванням: `~/.cache/SmartPhotoHub`, змінна `SMARTPHOTO_MODEL_DIR` перевизначає його. Після цього `--serve` не звертається до Інтернету, перевіряє наявність та контрольні суми і завантажує моделі. Не публікуйте модельний кеш у Git. Приклад запиту:

```powershell
curl.exe -fsS http://127.0.0.1:8768/health
curl.exe -fsS -H "Content-Type: application/octet-stream" --data-binary "@photo.jpg" http://127.0.0.1:8768/analyze
```

Сервер слухає тільки loopback і обслуговує запити послідовно; не виставляйте його напряму в Інтернет. Приймає JPEG, PNG, WEBP до 10 МіБ і 20 Мп, без анімації. Обмеження MVC може бути суворішим. Невідомий формат чи розмір повертають HTTP 400 / 413 / 415. Коли моделі не запущено, сторінка MVC має показати помилку доступу до провайдера. Очікуйте кілька секунд при підготовці моделі та CPU-аналізі; час залежить від обладнання.

- [Модель ViT–GPT2 від nlpconnect](https://huggingface.co/nlpconnect/vit-gpt2-image-captioning) та [експорт Xenova в ONNX](https://huggingface.co/Xenova/vit-gpt2-image-captioning/tree/077550ae0729f9af280c9d885ea9b0380fc8e815), картка позначає Apache-2.0. Генерація: ViT 224×224 та GPT-2 з beam search (4 промені) до 28 нових токенів, без повторів триграм. Оцінка надійності цілого опису не калібрована, тому `descriptionConfidence` дорівнює `null`, а не вигаданому числу.
- [YOLOX-Nano 0.1.1rc0 від Megvii](https://github.com/Megvii-BaseDetection/YOLOX/blob/main/demo/ONNXRuntime/README.md) використовує вхід 416×416 і 80 класів [COCO](https://cocodataset.org/). Код YOLOX ліцензований Apache-2.0; офіційні релізні ваги завантажуються для локального використання, не перевидаються в цьому репозиторії. Для кожного класу беремо максимальну оцінку `objectness × class` серед кандидатів, залишаємо до 8 різних тегів із порогом 0,25. Це сирі оцінки детектора, не калібровані імовірності. Якщо жоден об’єкт не перевищив поріг, список тегів порожній.
- Результат обох моделей може бути помилковим, особливо для рідкісних об’єктів, тексту, неоднозначних сцен або при поганому освітленні. Опис і теги дають різні моделі, тому вони не завжди збігаються. Режим не є Azure і не використовує ключів.
