import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intl/intl.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';
import 'expenses.dart';
import 'manage.dart';
import 'sales.dart';
import 'stock.dart';
import 'tickets.dart';
import 'work.dart';

/// Khung chính: thanh điều hướng dưới, chỉ hiện các mục người dùng có quyền.
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int index = 0;

  @override
  Widget build(BuildContext context) {
    final tabs = <(String, IconData, IconData, Widget)>[
      ('Trang chủ', Icons.home_outlined, Icons.home_rounded, const DashboardScreen()),
      if (api.can('Customers.View') || api.can('Leads.View') || api.can('Opportunities.View')) ('Kinh doanh', Icons.storefront_outlined, Icons.storefront, const SalesScreen()),
      if (api.can('Activities.View')) ('Công việc', Icons.event_note_outlined, Icons.event_note, const WorkScreen()),
      if (api.can('Tickets.View')) ('Hỗ trợ', Icons.support_agent_outlined, Icons.support_agent, const TicketsScreen()),
    ];
    if (index >= tabs.length) index = 0;
    return Scaffold(
      body: tabs[index].$4,
      bottomNavigationBar: tabs.length < 2
          ? null
          : NavigationBar(
              selectedIndex: index,
              onDestinationSelected: (i) => setState(() => index = i),
              destinations: [for (final t in tabs) NavigationDestination(icon: Icon(t.$2), selectedIcon: Icon(t.$3), label: t.$1)],
            ),
    );
  }
}

class DashboardScreen extends StatelessWidget {
  const DashboardScreen({super.key});

  Future<void> push(BuildContext context, Widget page, [VoidCallback? then]) async {
    await Navigator.push(context, MaterialPageRoute(builder: (_) => page));
    then?.call();
  }

  Future<void> confirmLogout(BuildContext context) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(title: const Text('Đăng xuất?'), actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Huỷ')),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Đăng xuất')),
      ]),
    );
    if (ok == true) await api.logout();
  }

  Widget header(BuildContext context, Map<String, dynamic> d, VoidCallback reload) {
    final name = api.me?['fullName'] as String? ?? '';
    final sales = api.can('Opportunities.View');
    final unread = d['unreadNotifications'] as num;
    const soft = TextStyle(color: Colors.white70, fontSize: 13);
    return AnnotatedRegion<SystemUiOverlayStyle>(
      value: SystemUiOverlayStyle.light,
      child: Container(
        padding: EdgeInsets.fromLTRB(20, MediaQuery.paddingOf(context).top + 14, 12, 56),
        decoration: const BoxDecoration(gradient: heroGradient, borderRadius: BorderRadius.vertical(bottom: Radius.circular(28))),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Initials(name, onDark: true),
            const SizedBox(width: 12),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(DateFormat("EEEE, dd/MM", 'vi').format(DateTime.now()), style: soft),
                Text(name, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(color: Colors.white, fontSize: 18, fontWeight: FontWeight.w700)),
              ]),
            ),
            IconButton(
              tooltip: 'Thông báo',
              onPressed: () => push(context, const NotificationsScreen(), reload),
              icon: Badge(isLabelVisible: unread > 0, label: Text('$unread'), child: const Icon(Icons.notifications_outlined, color: Colors.white)),
            ),
            IconButton(tooltip: 'Đăng xuất', onPressed: () => confirmLogout(context), icon: const Icon(Icons.logout_rounded, color: Colors.white)),
          ]),
          const SizedBox(height: 22),
          Text(sales ? 'Pipeline đang mở' : 'Phiếu hỗ trợ đang mở', style: soft),
          Text(sales ? '${shortMoney(d['openPipeline'])}${(d['openPipeline'] as num) >= 1e6 ? '' : ' đ'}' : '${d['openTickets']}',
              style: const TextStyle(color: Colors.white, fontSize: 36, fontWeight: FontWeight.w800, height: 1.25)),
          if (sales) Text('${d['openOpportunities']} cơ hội · thắng trong tháng ${shortMoney(d['wonThisMonth'])} đ', style: soft),
        ]),
      ),
    );
  }

  Widget stat(String label, Object? value, Color color, VoidCallback? onTap) => Expanded(
        child: InkWell(
          borderRadius: BorderRadius.circular(12),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 6),
            child: Column(children: [
              Text('$value', style: TextStyle(fontSize: 24, fontWeight: FontWeight.w800, color: color)),
              const SizedBox(height: 2),
              Text(label, textAlign: TextAlign.center, style: const TextStyle(fontSize: 12, color: muted)),
            ]),
          ),
        ),
      );

  Widget action(String label, IconData icon, Color color, VoidCallback onTap) => SizedBox(
        width: 84,
        child: InkWell(
          borderRadius: BorderRadius.circular(16),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 6),
            child: Column(children: [
              IconBadge(icon, color, size: 52),
              const SizedBox(height: 6),
              Text(label, textAlign: TextAlign.center, maxLines: 2, style: const TextStyle(fontSize: 12, color: ink)),
            ]),
          ),
        ),
      );

  @override
  Widget build(BuildContext context) => Scaffold(
        body: Loader<(Map<String, dynamic>, List<Map<String, dynamic>>)>(
          load: () async {
            final home = await api.get('mobile/v1/home');
            final today = api.can('Activities.View') ? await api.list('mobile/v1/activities', {'scope': 'today'}) : <Map<String, dynamic>>[];
            return (home, today);
          },
          builder: (context, data, reload) {
            final d = data.$1;
            final urgent = (d['urgent'] as num? ?? 0) + (d['careOverdue'] as num? ?? 0);
            final actions = <Widget>[
              if (api.can('Leads.Create')) action('Thêm lead', Icons.person_add_alt_1, brand, () => push(context, const LeadForm(), reload)),
              if (api.can('Tickets.Create')) action('Tạo phiếu', Icons.confirmation_number, violet, () => push(context, const TicketForm(), reload)),
              if (api.isManager && api.can('Kpi.View')) action('KPI đội', Icons.leaderboard, green, () => push(context, const TeamKpiScreen())),
              if (api.can('Invoices.View')) action('Công nợ', Icons.account_balance_wallet, amber, () => push(context, const ReceivablesScreen())),
              if (api.can('Expenses.View')) action('Chi phí', Icons.receipt_long, violet, () => push(context, const ExpensesScreen(), reload)),
              if (api.can('Orders.View'))
                action((d['deliveries'] as num? ?? 0) > 0 ? 'Giao hàng (${d['deliveries']})' : 'Giao hàng', Icons.local_shipping, sky, () => push(context, const DeliveriesScreen(), reload)),
              if (api.can('Inventory.View') || api.can('Products.View')) action('Tồn kho', Icons.inventory_2, green, () => push(context, const StockScreen())),
              if (api.can('Approvals.View') || (api.isManager && api.can('Quotes.View')))
                action((d['pendingApprovals'] as num? ?? 0) > 0 ? 'Duyệt (${d['pendingApprovals']})' : 'Duyệt', Icons.fact_check,
                    (d['pendingApprovals'] as num? ?? 0) > 0 ? red : sky, () => push(context, const ApprovalsScreen(), reload)),
              if (api.can('Complaints.View') || api.can('Assets.View') || api.can('Customers.View'))
                action(urgent > 0 ? 'Việc gấp ($urgent)' : 'Việc gấp', Icons.priority_high, urgent > 0 ? red : amber, () => push(context, const UrgentScreen(), reload)),
            ];
            return [
              header(context, d, reload),
              // Thẻ số liệu đè lên phần đầu trang
              Transform.translate(
                offset: const Offset(0, -38),
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  AppCard(
                    margin: const EdgeInsets.symmetric(horizontal: 16),
                    padding: const EdgeInsets.symmetric(vertical: 10, horizontal: 6),
                    child: Row(children: [
                      stat('Việc hôm nay', d['todayActivities'], brand, null),
                      stat('Quá hạn', d['overdueActivities'], (d['overdueActivities'] as num) > 0 ? red : ink, null),
                      if (api.can('Tickets.View')) ...[
                        stat('Phiếu mở', d['openTickets'], ink, null),
                        stat('Trễ SLA', d['breachedTickets'], (d['breachedTickets'] as num) > 0 ? red : ink, null),
                      ],
                    ]),
                  ),
                  if (actions.isNotEmpty) ...[
                    const Section('Thao tác nhanh'),
                    Padding(padding: const EdgeInsets.symmetric(horizontal: 10), child: Wrap(alignment: WrapAlignment.start, children: actions)),
                  ],
                  if (data.$2.isNotEmpty) const Section('Lịch hôm nay'),
                  for (final a in data.$2.take(4)) ActivityTile(a, reload: reload),
                  if (d['kpi'] != null) ...[
                    const Section('KPI tháng này'),
                    AppCard(margin: const EdgeInsets.symmetric(horizontal: 16), child: KpiBars(d['kpi'] as List)),
                  ],
                ]),
              ),
            ];
          },
        ),
      );
}
