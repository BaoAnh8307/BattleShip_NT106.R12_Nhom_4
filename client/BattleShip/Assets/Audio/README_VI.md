# Battleship – Audio đã chốt

Bộ âm thanh này gộp các asset đã được chốt trước đó và 6 file nguồn mới trong `nhac.rar`.

## Cấu trúc

- `BGM/bgm_lobby.wav`: nhạc ở Lobby / khu vực chờ.
- `BGM/bgm_battle.wav`: chỉ phát trong giai đoạn đặt tàu / setup; dừng ngay khi trận đấu thực sự bắt đầu.
- `SFX/sfx_ship_place.wav`: âm thanh đặt tàu, đã cắt lấy đúng **2,000 giây cuối** của nguồn.
- `SFX/sfx_invalid.wav`: âm thanh thao tác không hợp lệ, giữ **1,000 giây đầu** và fade-out nhẹ 50 ms cuối.
- `SFX/sfx_sunk.wav`: tàu bị đánh chìm.
- `SFX/sfx_victory.wav`: hiệu ứng chiến thắng.
- `SFX/sfx_defeat.wav`: hiệu ứng thất bại.
- `SFX/sfx_fire.wav`: bắn; đã giảm biên độ còn 50% (xấp xỉ -6 dB).
- `SFX/sfx_hit.wav`: trúng tàu; đã giảm biên độ còn 50% (xấp xỉ -6 dB).
- `SFX/sfx_ui_click.wav`: click giao diện.
- `SFX/sfx_timer_tick.wav`: tick đồng hồ.

## Quy tắc phát âm thanh đã thống nhất

1. Lobby / Waiting: phát `bgm_lobby`.
2. Đặt tàu / Setup: phát `bgm_battle`; khi `GAME_START` thì dừng.
3. Đang combat: **không phát BGM**, chỉ phát SFX.
4. `sfx_timer_tick` chỉ phát trong 10 giây cuối của lượt người chơi hiện tại.
5. Khi `GAME_OVER`: phát đúng một cue Victory hoặc Defeat trước. Chỉ sau khi cue kết thúc mới khởi động lại `bgm_lobby`; không để hai track chồng nhau và tránh khởi động Lobby BGM trùng lặp khi chuyển màn hình sớm.

## Định dạng

Toàn bộ file trong bộ này được xuất thành WAV PCM signed 16-bit, 44.1 kHz. Số kênh được giữ theo nguồn. Riêng hai SFX `fire` và `hit` được giảm âm lượng như ghi ở trên.

Lưu ý: thời lượng thực tế của `sfx_victory.wav` sau khi giải nén nguồn là khoảng 2,19 giây (không phải 3,8 giây như thời lượng từng được ghi ở trang giới thiệu). File được giữ nguyên nội dung thực tế, không tự thêm khoảng lặng.
