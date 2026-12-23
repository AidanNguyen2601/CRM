/* Khung chat CRM cho website.
   Nhúng: <script src="https://<địa chỉ CRM>/js/crm-chat.js?k=<mã nhúng>" async></script>
   Tạo nút chat góc phải dưới; bấm mở iframe /chat/frame (nội dung chat chạy trên tên miền CRM). */
(function () {
    var s = document.currentScript;
    if (!s || window.__crmChat) return;
    window.__crmChat = true;
    var src = new URL(s.src), key = src.searchParams.get('k') || '', base = src.origin;
    var color = s.getAttribute('data-color') || '#3B4FD8';

    var btn = document.createElement('button');
    btn.type = 'button';
    btn.setAttribute('aria-label', 'Chat');
    btn.innerHTML = '<svg viewBox="0 0 24 24" width="26" height="26" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>';
    btn.style.cssText = 'position:fixed;right:20px;bottom:20px;width:58px;height:58px;border-radius:50%;border:0;cursor:pointer;z-index:2147483646;' +
        'box-shadow:0 6px 20px rgba(0,0,0,.25);display:flex;align-items:center;justify-content:center;background:' + color;

    var frame = null;
    function open() {
        if (!frame) {
            frame = document.createElement('iframe');
            frame.src = base + '/chat/frame?k=' + encodeURIComponent(key);
            frame.title = 'Chat';
            frame.style.cssText = 'position:fixed;right:20px;bottom:90px;width:360px;max-width:calc(100vw - 40px);height:520px;max-height:calc(100vh - 120px);' +
                'border:0;border-radius:16px;box-shadow:0 10px 40px rgba(0,0,0,.25);z-index:2147483647;background:#fff';
            document.body.appendChild(frame);
        } else frame.style.display = frame.style.display === 'none' ? '' : 'none';
    }
    btn.addEventListener('click', open);
    window.addEventListener('message', function (e) {
        if (e.origin === base && e.data && e.data.crmChat === 'close' && frame) frame.style.display = 'none';
    });
    if (document.body) document.body.appendChild(btn);
    else document.addEventListener('DOMContentLoaded', function () { document.body.appendChild(btn); });
})();
