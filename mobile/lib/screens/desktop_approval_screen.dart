import 'dart:async';
import 'dart:io';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import '../services/desktop_approval.dart';
import '../services/kuro_login.dart';
import '../widgets/companion_widgets.dart';

class DesktopApprovalScreen extends StatefulWidget {
  const DesktopApprovalScreen({super.key, required this.session});
  final KuroLoginSession session;

  @override
  State<DesktopApprovalScreen> createState() => _DesktopApprovalScreenState();
}

class _DesktopApprovalScreenState extends State<DesktopApprovalScreen> {
  DesktopApproval? _target;
  String? _error;
  bool _sending = false;
  int _attempt = 0;

  void _retry() => setState(() {
    _target = null;
    _error = null;
    _attempt++;
  });

  void _failed(String message) => setState(() {
    _target = null;
    _sending = false;
    _error = message;
  });

  void _scan(BarcodeCapture capture) {
    if (!mounted || _target != null || _error != null) return;
    final codes = capture.barcodes.where(
      (b) => b.format == BarcodeFormat.qrCode,
    );
    if (codes.isEmpty) return;
    final raw = codes.length == 1 ? codes.single.rawValue : null;
    if (raw == null) return _failed('请将一个清晰的授权码放入取景框');
    try {
      final target = DesktopApproval.parse(raw, widget.session);
      setState(() => _target = target);
    } on DesktopApprovalException catch (error) {
      _failed(error.message);
    }
  }

  Future<void> _confirm() async {
    final target = _target;
    if (_sending || target == null) return;
    setState(() => _sending = true);
    try {
      await target.send();
    } on DesktopApprovalException catch (error) {
      if (mounted) _failed(error.message);
      return;
    } on TlsException {
      if (mounted) _failed('无法验证电脑证书，请在本人电脑上重新生成授权码');
      return;
    } on TimeoutException {
      if (mounted) _failed('连接超时，请检查电脑上的授权结果');
      return;
    } on IOException {
      if (mounted) _failed('连接中断，请检查两端是否在同一局域网并查看电脑上的授权结果');
      return;
    }
    if (!mounted) return;
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(const SnackBar(content: Text('电脑已收到授权，请在电脑上查看登录结果')));
    Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) {
    final session = widget.session;
    final game = switch (session.gameId) {
      3 => '鸣潮',
      2 => '战双帕弥什',
      _ => throw StateError('不支持的游戏'),
    };
    return PopScope(
      canPop: !_sending,
      child: Scaffold(
        appBar: AppBar(
          title: const Text('随行端授权'),
          automaticallyImplyLeading: !_sending,
        ),
        body: SafeArea(
          child: Align(
            alignment: Alignment.topCenter,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 440),
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(20, 12, 20, 28),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    MotionEntry(
                      child: SurfaceCard(
                        color: const Color(0xFFEAF0FF),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              '$game · ${session.roleName}',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 4),
                            Text('UID ${session.uid}'),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 16),
                    AnimatedSwitcher(
                      duration: motionDuration(context, 180),
                      child: switch ((_error, _target)) {
                        (final String message, _) => EmptyPanel(
                          icon: Icons.error_outline_rounded,
                          title: '未完成授权',
                          description: message,
                          action: _rescan(),
                        ),
                        (_, final DesktopApproval target) => _confirmation(
                          target,
                        ),
                        _ => _scanner(_attempt),
                      },
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _scanner(int attempt) => Column(
    key: ValueKey(attempt),
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      const SectionHeading(
        title: '只扫描本人电脑上的二维码',
        caption: '两端连接同一局域网，在电脑上打开账号 → 库街区账号 → 随行端授权 → 生成二维码',
      ),
      ClipRRect(
        borderRadius: BorderRadius.circular(24),
        child: AspectRatio(
          aspectRatio: 1,
          child: MobileScanner(
            onDetect: (capture) {
              if (attempt == _attempt) _scan(capture);
            },
            onDetectError: (_, _) {
              if (mounted && attempt == _attempt && _target == null) {
                _failed('无法读取二维码，请重新扫码');
              }
            },
            errorBuilder: (context, error) => Center(
              child: SingleChildScrollView(
                child: EmptyPanel(
                  icon: Icons.no_photography_outlined,
                  title: '无法打开相机',
                  description:
                      error.errorCode == MobileScannerErrorCode.permissionDenied
                      ? '请在系统设置中允许 McKuro 随行使用相机，然后重试'
                      : '请检查相机是否被其他应用占用',
                  action: _rescan(),
                ),
              ),
            ),
          ),
        ),
      ),
    ],
  );

  Widget _confirmation(DesktopApproval target) => Column(
    key: const ValueKey('confirmation'),
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      const SectionHeading(title: '确认在这台电脑登录'),
      SurfaceCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(target.name, style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 4),
            Text('${target.host}:${target.port}'),
          ],
        ),
      ),
      const SizedBox(height: 16),
      const Text('仅扫描本人电脑生成的授权码，请勿扫描他人转发的图片。确认后，这台电脑将获得你的库街区账号登录凭据。'),
      const SizedBox(height: 20),
      ActionButton(
        label: _sending ? '正在授权' : '确认授权',
        icon: Icons.verified_user_outlined,
        onPressed: _sending ? null : _confirm,
      ),
      const SizedBox(height: 8),
      _rescan(),
    ],
  );

  Widget _rescan() => ActionButton(
    label: '重新扫码',
    icon: Icons.qr_code_scanner_rounded,
    tonal: true,
    onPressed: _sending ? null : _retry,
  );
}
