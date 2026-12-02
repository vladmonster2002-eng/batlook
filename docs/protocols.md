# Найденные протоколы

## Attack Shark X11 — донгл 2.4 ГГц

- USB: `1D57:FA60`, в системе — «2.4G Wireless Device»
- Интерфейс: `mi_02 & col03`, usage page `0x000A`, входной отчёт 5 байт, report ID `0x03`
- Донгл **сам присылает** отчёт (запрашивать ничего не нужно):

```
03 55 40 <state> <percent>
```

| Байт | Значение |
|---|---|
| 0 | report ID `0x03` |
| 1–2 | `55 40` — сигнатура |
| 3 | состояние: `01` — от батареи, `03` — на зарядке (бит `0x02`) |
| 4 | заряд, % (`0x52` = 82%) |

Замечания: сразу после снятия с зарядки может кратковременно прийти `100%`, затем значение возвращается к реальному. Первый отчёт приходил ~1.5 с после открытия интерфейса.

## HyperX Cloud III S Wireless — донгл 2.4 ГГц (не завершено)

- USB: `03F0:06BE`
- Интерфейс: `mi_03 & col05`, usage page `0x01C0`, отчёты 64 байта, report ID `0x0C` (запрос/ответ) и `0x0D` (события)
- События (`0D 02 03 00 <код> <значение>`): `0C` — подключение (`01` = подключены), `03` — микрофон (`01` = выключен)
- Ответ на запрос заряда, перехваченный при работе NGENUITY:

```
0C 02 03 01 00 06 <percent> <mV hi> <mV lo>
```

  пример: `0C 02 03 01 00 06 58 0F B8` → 88%, 4024 мВ

- Формат **запроса** не найден: `0C 02 03 00 00 06` и `0C 02 03 00 06` ответа не дали. Нужна запись USB-трафика NGENUITY (Wireshark + USBPcap).

## Logitech HID++ 2.0 (built-in driver, `src/Vendors.cs`)

- Channel: VID `046D`, usage page `FF00`, usage `0002` (long reports, ID `0x11`, 20 bytes).
- Request: `11 <device index> <feature index> <function<<4 | sw id> <16 bytes params>`; device index `FF` = the device itself, `01..06` = receiver slots.
- Root (feature index `00`): function 0 = get feature index by feature ID, function 1 = ping.
- `0x1004` Unified Battery, function 1: `[state of charge %] [level flags 1/2/4/8] [charging: 0 no, 1 yes, 2 slow, 3 complete]`.
- `0x1000` Battery Status, function 0: `[level %] [next level] [status: 0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow]`.
- `0x1001` Battery Voltage, function 0: `[mV hi] [mV lo] [flags, bit 7 = on charger]` → % via a Li-ion curve.
- `0x0005` Device Name: function 0 = length, 1 = name chunk from offset, 2 = type (0 keyboard, 3 mouse, 4 touchpad, 5 trackball…).
- Errors: `11 <idx> FF <feature index> <function|sw id> <code>`.

## Razer (built-in driver)

- Feature report ID 0, 90 bytes: `status, transaction id, remaining(2), protocol, data size, class, command, args[80], crc (xor of bytes 2..87), reserved`.
- Battery: class `07` command `80`, size 2 → `args[1]` = 0..255. Charging: class `07` command `84` → `args[1]` = 1.
- Status: `01` busy, `02` ok, `03` failure, `04` timeout, `05` not supported. Transaction id `1F` / `FF` / `3F` depending on the model.

## Xenta / BK3633 (built-in driver)

- VID `1D57`, channel usage page `000A`, 5-byte input report `03 <model id> <event> <p1> <p2>`; sent by the dongle without any request.
- Event `40` / `41` = battery: `p1` 1 on battery, 2 fully charged (sent once), 3 charging / wired; `p2` = percent.
- Model id `55` = Attack Shark X11 (handled by its devices.ini profile).

## CompX (built-in driver)

- VIDs `3554`, `373B`; channel with 17-byte input and output reports, report ID `08`.
- Frame: `08 <cmd> <14 bytes> <checksum>`, checksum = `0x55 - sum(bytes 0..15)` (mod 256); answers use the same check.
- `03` status → byte 6: 1 = mouse reachable. `04` power → byte 6 = percent, byte 7 = charging, bytes 8–9 = mV (big endian).
- Same commands as Linux `hid-kysona` (Kysona M600 `3554:F57C/F57D`) and `hid-pulsar`; ATK VXE R1 SE+ = `3554:F58F` wired, `373B:1085` dongle.
