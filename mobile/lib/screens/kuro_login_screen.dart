import 'dart:async';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import '../services/kuro_login.dart';
import '../widgets/companion_widgets.dart';
import 'desktop_approval_screen.dart';
import 'geetest_screen.dart';

class KuroLoginScreen extends StatefulWidget {
  const KuroLoginScreen({super.key});

  @override
  State<KuroLoginScreen> createState() => _KuroLoginScreenState();
}

class _KuroLoginScreenState extends State<KuroLoginScreen> {
  final _client = KuroLoginClient();
  final _mobile = TextEditingController();
  final _code = TextEditingController();
  Timer? _timer;
  int _seconds = 0;
  bool _busy = false;
  String? _error;
  int _gameId = 3;
  List<KuroBoundRole>? _roles;

  @override
  void dispose() {
    _timer?.cancel();
    _mobile.dispose();
    _code.dispose();
    _client.close();
    super.dispose();
  }

  Future<void> _run(Future<void> Function() task) async {
    if (_busy) return;
    FocusScope.of(context).unfocus();
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await task();
    } on KuroLoginException catch (error) {
      _error = error.message;
    } on TimeoutException {
      _error = '请求超时，请稍后重试';
    } on Exception {
      _error = '无法连接库街区，请检查网络后重试';
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _sendSms() async {
    final mobile = _mobile.text;
    if (!KuroLoginClient.mobilePattern.hasMatch(mobile)) {
      throw const KuroLoginException('请输入正确的 11 位手机号');
    }
    final proof = await Navigator.of(
      context,
    ).push<String>(MaterialPageRoute(builder: (_) => const GeetestScreen()));
    if (!mounted || proof == null) return;
    await _client.sendSms(mobile, proof);
    if (!mounted) return;
    _code.clear();
    _seconds = 60;
    _timer = Timer.periodic(const Duration(seconds: 1), (timer) {
      setState(() => _seconds--);
      if (_seconds == 0) timer.cancel();
    });
  }

  Future<void> _login() async {
    await _client.login(_code.text);
    if (!mounted) return;
    _timer?.cancel();
    _mobile.clear();
    _code.clear();
    await _loadRoles(_gameId);
  }

  Future<void> _loadRoles(int gameId) async {
    setState(() {
      _gameId = gameId;
      _roles = null;
    });
    _roles = await _client.roles(gameId);
  }

  void _select(KuroLoginSession session) {
    if (ModalRoute.of(context)?.isCurrent != true) return;
    Navigator.of(context).pushReplacement(
      MaterialPageRoute<void>(
        builder: (_) => DesktopApprovalScreen(session: session),
      ),
    );
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('库街区登录')),
    body: SafeArea(
      child: ListView(
        padding: const EdgeInsets.fromLTRB(20, 8, 20, 28),
        children: [
          AnimatedSwitcher(
            duration: motionDuration(context),
            child: _client.loggedIn ? _rolePicker() : _loginForm(),
          ),
          if (_busy) ...[
            const SizedBox(height: 16),
            const LinearProgressIndicator(),
          ],
          if (_error case final message?) ...[
            const SizedBox(height: 12),
            Semantics(
              liveRegion: true,
              child: Text(
                message,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            ),
          ],
        ],
      ),
    ),
  );

  Widget _loginForm() => Column(
    key: const ValueKey('sms'),
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      const SectionHeading(title: '登录本人账号', caption: '登录后选择绑定角色，扫码并确认后才会授权电脑'),
      SurfaceCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            TextField(
              controller: _mobile,
              readOnly: _busy || _client.codeSent,
              keyboardType: TextInputType.phone,
              enableIMEPersonalizedLearning: false,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              maxLength: 11,
              style: const TextStyle(fontSize: 16),
              decoration: const InputDecoration(
                labelText: '手机号',
                prefixText: '+86  ',
                counterText: '',
              ),
            ),
            if (_client.codeSent) ...[
              Align(
                alignment: Alignment.centerRight,
                child: PressScale(
                  child: TextButton(
                    onPressed: _busy
                        ? null
                        : () => setState(() {
                            _client.changeMobile();
                            _mobile.clear();
                            _code.clear();
                            _error = null;
                          }),
                    child: const Text('更换手机号'),
                  ),
                ),
              ),
              TextField(
                controller: _code,
                readOnly: _busy,
                keyboardType: TextInputType.number,
                inputFormatters: [FilteringTextInputFormatter.digitsOnly],
                obscureText: true,
                autocorrect: false,
                enableSuggestions: false,
                enableIMEPersonalizedLearning: false,
                style: const TextStyle(fontSize: 16, letterSpacing: 3),
                decoration: const InputDecoration(labelText: '短信验证码'),
                onSubmitted: (_) => _run(_login),
              ),
              const SizedBox(height: 16),
              ActionButton(
                label: '登录并查看角色',
                icon: Icons.login_rounded,
                onPressed: _busy ? null : () => _run(_login),
              ),
            ],
            const SizedBox(height: 14),
            ActionButton(
              label: _seconds > 0
                  ? '稍后重发（$_seconds 秒）'
                  : _client.codeSent
                  ? '重新获取验证码'
                  : '获取短信验证码',
              icon: Icons.sms_outlined,
              tonal: _client.codeSent,
              onPressed: _busy || _seconds > 0 ? null : () => _run(_sendSms),
            ),
          ],
        ),
      ),
      const SizedBox(height: 16),
      const Text('手机号和短信验证码只提交给库街区，随行端不会保存或发送给电脑。'),
    ],
  );

  Widget _rolePicker() => Column(
    key: const ValueKey('roles'),
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      const SectionHeading(title: '选择绑定角色', caption: '选择一个角色核对账号，下一步扫描电脑上的登录码'),
      Wrap(
        spacing: 12,
        runSpacing: 8,
        children: [
          for (final game in const {3: '鸣潮', 2: '战双帕弥什'}.entries)
            PressScale(
              child: ChoiceChip(
                label: Text(game.value),
                selected: _gameId == game.key,
                onSelected: _busy
                    ? null
                    : (selected) {
                        if (selected) _run(() => _loadRoles(game.key));
                      },
              ),
            ),
        ],
      ),
      const SizedBox(height: 16),
      if (_roles case final roles?)
        if (roles.isEmpty)
          const EmptyPanel(
            icon: Icons.person_outline_rounded,
            title: '未找到绑定角色',
            description: '请切换游戏，或前往库街区绑定角色',
          )
        else
          for (final role in roles)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: SurfaceCard(
                onTap: () => _select(role.session),
                child: Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            role.session.roleName,
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 4),
                          if (role.server case final server?)
                            Text('区服  $server'),
                          Text('UID  ${role.session.uid}'),
                        ],
                      ),
                    ),
                    const SizedBox(width: 8),
                    const Icon(Icons.qr_code_scanner_rounded, color: brandBlue),
                  ],
                ),
              ),
            )
      else if (!_busy)
        ActionButton(
          label: '重新获取角色',
          icon: Icons.refresh_rounded,
          onPressed: () => _run(() => _loadRoles(_gameId)),
        ),
    ],
  );
}
