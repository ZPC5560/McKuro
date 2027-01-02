import 'dart:async';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:webview_flutter/webview_flutter.dart';
import '../services/kuro_login.dart';
import '../widgets/companion_widgets.dart';

/// 只加载极验页面。手机号、短信码和库街区登录信息均不传入 WebView。
class GeetestScreen extends StatefulWidget {
  const GeetestScreen({super.key});

  @override
  State<GeetestScreen> createState() => _GeetestScreenState();
}

class _GeetestScreenState extends State<GeetestScreen> {
  static const _origin = 'https://mckuro.invalid/';
  static const _html =
      '''
<!doctype html>
<html lang="zh-CN">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<style>
body { margin:0; padding:24px 8px; color:#17212e; text-align:center; font:16px sans-serif }
#captcha { max-width:320px; margin:16px auto 0; display:flex; justify-content:center }
#captcha iframe { max-width:100% }
</style>
<p id="prompt">正在加载极验…</p>
<div id="captcha"></div>
<script>
function failed() { KuroCaptcha.postMessage('error'); }
</script>
<script src="https://static.geetest.com/v4/gt4.js" onerror="failed()"></script>
<script>
initGeetest4({
  captchaId: '${KuroLoginClient.captchaId}',
  // bind 模式不渲染内嵌按钮，onReady 后 showCaptcha() 直接弹出验证浮层
  // （float 模式下 showCaptcha 调用成功但浮层不显示，已在桌面浏览器核实）。
  product: 'bind', https: true, language: 'zho', onError: failed
}, function (captcha) {
  // 浮层 DOM 在 appendTo 挂载完成后才可弹出；onReady 与 appendTo 的触发
  // 顺序没有保证，因此在 appendTo 之后延时调用。
  captcha.onReady(function () {
    setTimeout(function () {
      try {
        captcha.showCaptcha();
        document.getElementById('prompt').textContent = '正在弹出人机验证…';
      } catch (e) {
        document.getElementById('prompt').textContent = '请点击下方按钮完成人机验证';
      }
    }, 300);
  }).onSuccess(function () {
    const result = captcha.getValidate();
    if (result) KuroCaptcha.postMessage(JSON.stringify(result));
    else failed();
  }).onClose(function () {
    // 用户主动关闭验证浮层：返回登录页，由用户决定是否重试。
    KuroCaptcha.postMessage('closed');
  }).onError(failed);
  captcha.appendTo('#captcha');
});
</script>
</html>
''';

  final _webView = WebViewController();
  late final Timer _timer;
  bool _failed = false;

  @override
  void initState() {
    super.initState();
    _timer = Timer(const Duration(minutes: 2), _fail);
    _load();
  }

  Future<void> _load() async {
    try {
      await _webView.setJavaScriptMode(JavaScriptMode.unrestricted);
      await _webView.setNavigationDelegate(
        NavigationDelegate(
          // 主框架只允许本源页面；极验浮层在 *.geetest.com 的 iframe 中加载，
          // 拦截子框架会让 showCaptcha() 弹出的验证永远无法显示。
          onNavigationRequest: (request) =>
              !request.isMainFrame ||
              request.url == _origin ||
              request.url == 'about:blank'
              ? NavigationDecision.navigate
              : NavigationDecision.prevent,
        ),
      );
      await _webView.addJavaScriptChannel(
        'KuroCaptcha',
        onMessageReceived: (message) {
          if (!mounted ||
              _failed ||
              ModalRoute.of(context)?.isCurrent != true) {
            return;
          }
          if (message.message == 'error') return _fail();
          if (message.message == 'closed') {
            _timer.cancel();
            if (mounted) Navigator.of(context).pop();
            return;
          }
          _timer.cancel();
          Navigator.of(context).pop(message.message);
        },
      );
      if (mounted) await _webView.loadHtmlString(_html, baseUrl: _origin);
    } on Exception {
      _fail();
    }
  }

  void _fail() {
    _timer.cancel();
    if (mounted) setState(() => _failed = true);
  }

  @override
  void dispose() {
    _timer.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('人机验证')),
    body: SafeArea(
      child: _failed
          ? ListView(
              padding: const EdgeInsets.all(20),
              children: [
                EmptyPanel(
                  icon: Icons.refresh_rounded,
                  title: '验证失败或已超时',
                  description: '请检查网络后重新获取短信验证码',
                  action: ActionButton(
                    label: '返回登录',
                    icon: Icons.arrow_back_rounded,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ),
              ],
            )
          : WebViewWidget(controller: _webView),
    ),
  );
}
