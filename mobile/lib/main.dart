// Keep one Material type system while flutter_markdown_plus uses the SDK types.
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'app_state.dart';
import 'screens/assistant_screen.dart';
import 'screens/connection_screen.dart';
import 'screens/overview_screen.dart';
import 'screens/roles_screen.dart';
import 'widgets/companion_widgets.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const McKuroApp());
}

class McKuroApp extends StatefulWidget {
  const McKuroApp({super.key, this.state});
  final AppState? state;

  @override
  State<McKuroApp> createState() => _McKuroAppState();
}

class _McKuroAppState extends State<McKuroApp> {
  late final AppState state;

  @override
  void initState() {
    super.initState();
    state = widget.state ?? AppState();
    if (widget.state == null) state.initialize();
  }

  @override
  void dispose() {
    if (widget.state == null) state.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final scheme = ColorScheme.fromSeed(
      seedColor: brandBlue,
      brightness: Brightness.light,
      surface: Colors.white,
    );
    return MaterialApp(
      title: 'McKuro 随行',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        useMaterial3: true,
        colorScheme: scheme,
        scaffoldBackgroundColor: pageBackground,
        splashFactory: NoSplash.splashFactory,
        fontFamilyFallback: const ['Noto Sans SC', 'sans-serif'],
        textTheme: const TextTheme(
          headlineLarge: TextStyle(
            fontSize: 32,
            height: 1.25,
            fontWeight: FontWeight.w700,
            letterSpacing: -1,
            color: ink,
          ),
          headlineMedium: TextStyle(
            fontSize: 27,
            height: 1.3,
            fontWeight: FontWeight.w700,
            letterSpacing: -.6,
            color: ink,
          ),
          titleLarge: TextStyle(
            fontSize: 18,
            fontWeight: FontWeight.w700,
            color: ink,
          ),
          titleMedium: TextStyle(
            fontSize: 16,
            fontWeight: FontWeight.w600,
            color: ink,
          ),
          bodyLarge: TextStyle(fontSize: 16, height: 1.6, color: ink),
          bodyMedium: TextStyle(fontSize: 14, height: 1.55, color: mutedInk),
          bodySmall: TextStyle(fontSize: 12, height: 1.5, color: mutedInk),
        ),
        appBarTheme: const AppBarTheme(
          backgroundColor: pageBackground,
          foregroundColor: ink,
          surfaceTintColor: Colors.transparent,
          centerTitle: false,
          elevation: 0,
        ),
        navigationBarTheme: NavigationBarThemeData(
          backgroundColor: Colors.white,
          indicatorColor: const Color(0xFFE9EFFF),
          height: 76,
          labelTextStyle: WidgetStateProperty.resolveWith(
            (states) => TextStyle(
              fontSize: 11,
              fontWeight: states.contains(WidgetState.selected)
                  ? FontWeight.w700
                  : FontWeight.w500,
              color: states.contains(WidgetState.selected)
                  ? brandBlue
                  : mutedInk,
            ),
          ),
          iconTheme: WidgetStateProperty.resolveWith(
            (states) => IconThemeData(
              size: 23,
              color: states.contains(WidgetState.selected)
                  ? brandBlue
                  : mutedInk,
            ),
          ),
        ),
        filledButtonTheme: FilledButtonThemeData(
          style: FilledButton.styleFrom(
            minimumSize: const Size(48, 48),
            padding: const EdgeInsets.symmetric(horizontal: 22, vertical: 14),
            textStyle: const TextStyle(
              fontFamily: 'Roboto',
              fontSize: 14,
              fontWeight: FontWeight.w600,
            ),
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(16),
            ),
            animationDuration: const Duration(milliseconds: 150),
          ),
        ),
        textButtonTheme: TextButtonThemeData(
          style: TextButton.styleFrom(
            minimumSize: const Size(44, 44),
            textStyle: const TextStyle(
              fontFamily: 'Roboto',
              fontSize: 14,
              fontWeight: FontWeight.w600,
            ),
          ),
        ),
        iconButtonTheme: IconButtonThemeData(
          style: IconButton.styleFrom(minimumSize: const Size(48, 48)),
        ),
        inputDecorationTheme: InputDecorationTheme(
          filled: true,
          fillColor: const Color(0xFFF4F6FA),
          contentPadding: const EdgeInsets.symmetric(
            horizontal: 16,
            vertical: 17,
          ),
          labelStyle: const TextStyle(fontSize: 16),
          hintStyle: const TextStyle(fontSize: 16, color: Color(0xFF929CAA)),
          border: OutlineInputBorder(
            borderRadius: BorderRadius.circular(16),
            borderSide: BorderSide.none,
          ),
          enabledBorder: OutlineInputBorder(
            borderRadius: BorderRadius.circular(16),
            borderSide: BorderSide.none,
          ),
          focusedBorder: OutlineInputBorder(
            borderRadius: BorderRadius.circular(16),
            borderSide: const BorderSide(color: brandBlue, width: 1.5),
          ),
        ),
        dividerTheme: const DividerThemeData(
          color: Color(0xFFEBEEF4),
          thickness: 1,
        ),
      ),
      home: AnimatedBuilder(
        animation: state,
        builder: (context, _) => state.initialized
            ? CompanionShell(state: state)
            : const Scaffold(
                body: Center(child: CircularProgressIndicator(strokeWidth: 2)),
              ),
      ),
    );
  }
}

class CompanionShell extends StatefulWidget {
  const CompanionShell({super.key, required this.state});
  final AppState state;

  @override
  State<CompanionShell> createState() => _CompanionShellState();
}

class _CompanionShellState extends State<CompanionShell> {
  int index = 0;

  void navigate(int value) => setState(() => index = value);

  @override
  Widget build(BuildContext context) {
    final state = widget.state;
    final pages = [
      OverviewScreen(state: state, navigate: navigate),
      RolesScreen(state: state, navigate: navigate),
      AssistantScreen(state: state, navigate: navigate),
      ConnectionScreen(state: state),
    ];
    return Scaffold(
      appBar: AppBar(
        titleSpacing: MediaQuery.sizeOf(context).width < 360 ? 14 : 22,
        title: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Image.asset(
              'assets/app-256.png',
              width: 32,
              height: 32,
              excludeFromSemantics: true,
            ),
            const SizedBox(width: 10),
            const Flexible(
              child: FittedBox(
                fit: BoxFit.scaleDown,
                child: Text(
                  'McKuro',
                  style: TextStyle(
                    fontSize: 18,
                    fontWeight: FontWeight.w800,
                    letterSpacing: -.5,
                  ),
                ),
              ),
            ),
            if (MediaQuery.sizeOf(context).width >= 360) ...[
              const SizedBox(width: 7),
              const Text('随行', style: TextStyle(fontSize: 12, color: mutedInk)),
            ],
          ],
        ),
        actions: [
          Padding(
            padding: const EdgeInsets.only(right: 20),
            child: StatusPill(
              label: state.isPaired ? '已配对' : '未连接',
              active: state.isPaired,
            ),
          ),
        ],
      ),
      body: SafeArea(
        top: false,
        child: Column(
          children: [
            if (state.busy) const LinearProgressIndicator(minHeight: 2),
            if (state.error != null)
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 8, 20, 0),
                child: Semantics(
                  liveRegion: true,
                  child: SurfaceCard(
                    color: const Color(0xFFFFEEEE),
                    padding: const EdgeInsets.all(14),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Icon(
                          Icons.info_outline_rounded,
                          color: Color(0xFFB23D3D),
                          size: 20,
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            state.error!,
                            style: const TextStyle(
                              fontSize: 13,
                              color: Color(0xFF932E2E),
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            Expanded(
              child: AnimatedSwitcher(
                duration: motionDuration(context),
                reverseDuration: motionDuration(context, 160),
                switchInCurve: Curves.easeOutCubic,
                switchOutCurve: Curves.easeIn,
                transitionBuilder: (child, animation) => FadeTransition(
                  opacity: animation,
                  child: SlideTransition(
                    position: Tween<Offset>(
                      begin: const Offset(.025, 0),
                      end: Offset.zero,
                    ).animate(animation),
                    child: child,
                  ),
                ),
                child: KeyedSubtree(key: ValueKey(index), child: pages[index]),
              ),
            ),
          ],
        ),
      ),
      bottomNavigationBar: PressScale(
        child: NavigationBar(
          selectedIndex: index,
          animationDuration: motionDuration(context, 180),
          onDestinationSelected: navigate,
          destinations: const [
            NavigationDestination(
              icon: Icon(Icons.dashboard_outlined),
              selectedIcon: Icon(Icons.dashboard_rounded),
              label: '概览',
            ),
            NavigationDestination(
              icon: Icon(Icons.people_outline_rounded),
              selectedIcon: Icon(Icons.people_rounded),
              label: '角色',
            ),
            NavigationDestination(
              icon: Icon(Icons.auto_awesome_outlined),
              selectedIcon: Icon(Icons.auto_awesome_rounded),
              label: '养成助手',
            ),
            NavigationDestination(
              icon: Icon(Icons.devices_outlined),
              selectedIcon: Icon(Icons.devices_rounded),
              label: '连接',
            ),
          ],
        ),
      ),
    );
  }
}
