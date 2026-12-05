# Discord + YouTube Unblock

Программа для Windows, которая возвращает доступ к **Discord и YouTube** и **не трогает остальной трафик**.

## Как работает

**Режим 1: обход DPI (по умолчанию).** Использует [zapret](https://github.com/bol-van/zapret) (`winws` + WinDivert).

- WinDivert перехватывает только порты Discord и YouTube: TCP 80/443/2053–8443, UDP 443 и голосовые 19294–19344/50000–50100.
- Внутри обход применяется только к доменам из списка (по SNI/Host) и к голосовому протоколу Discord (`--filter-l7=discord,stun`). Остальные пакеты проходят без изменений.
- Работает как служба Windows и включается сам при загрузке.
- **Автоподбор** перебирает стратегии и проверяет каждую на живых адресах Discord и YouTube, включая тест «обрыв после 16 КБ».

**Режим 2: VPN AmneziaWG только для Discord и YouTube.** Берёт ваш `.conf` и меняет `AllowedIPs` на подсети и текущие IP Discord и YouTube. Строку `DNS` убирает, так что системный DNS не меняется. Остальной интернет идёт напрямую.

## Обновление без переустановки

Все стратегии, домены и подсети хранятся в JSON-профиле ([profile.default.json](profile.default.json)).

- Кнопка **«Импорт конфига…»** принимает:
  - `.json` — профиль. Можно указать только часть полей, например только `strategies`; остальное возьмётся из встроенного профиля.
  - `.conf` — конфиг AmneziaWG.
- Если обход был включён, после импорта он перезапускается с новыми настройками.

Пример минимального JSON со свежей стратегией:

```json
{
  "name": "fix-2027-01",
  "strategies": [
    { "id": "new1", "name": "Новая стратегия",
      "blocks": ["--filter-tcp=443,2053,2083,2087,2096,8443 --hostlist=\"%LIST%\" --dpi-desync=multisplit --dpi-desync-split-seqovl=568 --dpi-desync-split-pos=1 --dpi-desync-split-seqovl-pattern=\"%BIN%tls_clienthello_www_google_com.bin\""] }
  ]
}
```

Подстановки: `%BIN%` — папка fake-пакетов, `%LIST%` — список доменов, `%IPSET%` — список подсетей.

## Логи для отладки

Кнопка **«Выгрузить логи»** собирает в один zip:

- лог программы, состояние и текущий профиль;
- состояние служб и WinDivert, конфликтующие программы (GoodbyeDPI, другой zapret);
- результат `winws --dry-run` по каждой стратегии и проверку доступности прямо сейчас;
- DNS-ответы, `ipconfig /all`, `route print`;
- конфиг AWG (приватные ключи вырезаются).

## Сборка

Нужны .NET SDK 10 и Inno Setup 6 (`winget install JRSoftware.InnoSetup`).

```powershell
.\build.ps1          # скачает zapret-win-bundle и AmneziaWG MSI, соберёт out\DiscordUnblock-Setup-*.exe
.\build.ps1 -Refresh # перекачать свежий zapret
.\build.ps1 -NoAwg   # без установщика AmneziaWG
```

## Состав

| Путь | Что это |
|---|---|
| `src/DiscordUnblock` | приложение (C# WinForms, self-contained single-file) |
| `profile.default.json` | встроенный профиль: стратегии, домены, подсети, адреса проверки |
| `installer/setup.iss` | установщик Inno Setup |
| `README-friend.txt` | инструкция для пользователя (ставится как «Инструкция.txt») |

Данные пользователя лежат в `C:\ProgramData\DiscordUnblock`: `profile.json`, `state.json`, `log.txt`, списки, конфиг AWG.

## Сторонние компоненты

- [zapret](https://github.com/bol-van/zapret) / [zapret-win-bundle](https://github.com/bol-van/zapret-win-bundle) — bol-van, MIT
- [WinDivert](https://github.com/basil00/WinDivert) — LGPLv3
- [AmneziaWG for Windows](https://github.com/amnezia-vpn/amneziawg-windows-client)
