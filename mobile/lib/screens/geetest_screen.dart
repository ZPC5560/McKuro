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
#captcha { max-width:320px; margin:auto }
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
  product: 'popup', https: true, language: 'zho', onError: failed
}, function (captcha) {
  captcha.onReady(function () {
    document.getElementById('prompt').textContent = '点击下方按钮完成人机验证';
  }).onSuccess(function () {
    const result = captcha.getValidate();
    if (result) KuroCaptcha.postMessage(JSON.stringify(result));
    else failed();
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
          onNavigationRequest: (request) =>
              request.url == _origin || request.url == 'about:blank'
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
