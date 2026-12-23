import 'dart:async';

import 'package:flutter/material.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';
import 'work.dart';

class SalesScreen extends StatefulWidget {
  const SalesScreen({super.key});

  @override
  State<SalesScreen> createState() => _SalesScreenState();
}

class _SalesScreenState extends State<SalesScreen> {
  final search = TextEditingController();
  Timer? debounce;
  String q = '';
  int version = 0;

  @override
  void dispose() {
    debounce?.cancel();
    super.dispose();
  }

  void onSearch(String value) {
    debounce?.cancel();
    debounce = Timer(const Duration(milliseconds: 400), () => setState(() => q = value.trim()));
  }

  Map<String, String> query([Map<String, String> extra = const {}]) => {'pageSize': '100', if (q.isNotEmpty) 'q': q, ...extra};

  @override
  Widget build(BuildContext context) {
    final tabs = <(String, String)>[
      if (api.can('Customers.View')) ('customers', 'Khách hàng'),
      if (api.can('Leads.View')) ('leads', 'Lead'),
      if (api.can('Opportunities.View')) ('opportunities', 'Cơ hội'),
    ];
    return DefaultTabController(
      length: tabs.length,
      child: Builder(builder: (context) {
        final controller = DefaultTabController.of(context);
        return Scaffold(
          appBar: AppBar(
            title: TextField(controller: search, onChanged: onSearch, decoration: const InputDecoration(hintText: 'Tìm kiếm...', prefixIcon: Icon(Icons.search), border: InputBorder.none)),
            bottom: TabBar(tabs: [for (final t in tabs) Tab(text: t.$2)]),
          ),
          body: TabBarView(children: [
            for (final t in tabs)
              switch (t.$1) {
                'customers' => customerList(),
                'leads' => leadList(),
                _ => opportunityList(),
              },
          ]),
          floatingActionButton: ListenableBuilder(
            listenable: controller,
            builder: (context, _) {
              if (tabs[controller.index].$1 != 'leads' || !api.can('Leads.Create')) return const SizedBox.shrink();
              return FloatingActionButton.extended(
                icon: const Icon(Icons.person_add),
                label: const Text('Lead mới'),
                onPressed: () async {
                  final saved = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => const LeadForm()));
                  if (saved == true) setState(() => version++);
                },
              );
            },
          ),
        );
      }),
    );
  }

  Widget customerList() => Loader<List<Map<String, dynamic>>>(
        key: ValueKey('c$q$version'),
        load: () => api.list('v1/customers', query()),
        builder: (context, items, reload) => [
          if (items.isEmpty) const Empty('Không có khách hàng.'),
          for (final c in items)
            RowCard(
              leading: Initials(c['name'] as String),
              title: c['name'] as String,
              subtitle: [c['code'], if (c['kind'] == 'Individual') 'Cá nhân', c['city'], c['industry']].whereType<String>().join(' · '),
              trailing: const Icon(Icons.chevron_right, color: muted),
              onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => CustomerScreen(c))),
            ),
        ],
      );

  Widget leadList() => Loader<List<Map<String, dynamic>>>(
        key: ValueKey('l$q$version'),
        load: () => api.list('v1/leads', query()),
        builder: (context, items, reload) => [
          if (items.isEmpty) const Empty('Không có lead.'),
          for (final l in items.reversed)
            RowCard(
              leading: Initials(l['fullName'] as String),
              title: l['fullName'] as String,
              subtitle: l['company'] as String?,
              footer: Wrap(spacing: 6, children: [
                Pill(leadStatuses[l['status']] ?? '', const {'New': sky, 'Contacted': amber, 'Qualified': green, 'Unqualified': muted, 'Converted': violet}[l['status']] ?? muted),
                Pill('${l['score'] ?? 0} điểm', brand),
              ]),
              onTap: () async {
                await Navigator.push(context, MaterialPageRoute(builder: (_) => LeadScreen(l)));
                reload();
              },
            ),
        ],
      );

  Widget opportunityList() => Loader<(List<Map<String, dynamic>>, Map<int, String>)>(
        key: ValueKey('o$q$version'),
        load: () async {
          var items = await api.list('v1/opportunities', {'pageSize': '100', 'open': 'true'});
          // API cơ hội không lọc theo từ khoá: lọc tại máy
          if (q.isNotEmpty) items = items.where((o) => (o['name'] as String).toLowerCase().contains(q.toLowerCase())).toList();
          final ids = items.map((o) => o['customerId']).whereType<int>().toSet();
          var names = <int, String>{};
          if (ids.isNotEmpty && api.can('Customers.View')) {
            final uri = ids.map((i) => 'ids=$i').join('&');
            names = {for (final c in await api.list('mobile/v1/customer-names?$uri')) c['id'] as int: c['name'] as String};
          }
          return (items, names);
        },
        builder: (context, data, reload) => [
          if (data.$1.isEmpty) const Empty('Không có cơ hội đang mở.'),
          for (final o in data.$1) OpportunityTile(o, customer: data.$2[o['customerId']], reload: reload),
        ],
      );
}

class OpportunityTile extends StatelessWidget {
  const OpportunityTile(this.opportunity, {super.key, this.customer, required this.reload});
  final Map<String, dynamic> opportunity;
  final String? customer;
  final VoidCallback reload;

  Future<void> changeStage(BuildContext context) async {
    final stage = await showModalBottomSheet<String>(
      context: context,
      builder: (c) => SafeArea(
        child: ListView(shrinkWrap: true, children: [
          const Section('Chuyển giai đoạn'),
          for (final s in stages.entries)
            ListTile(title: Text(s.value), selected: s.key == opportunity['stage'], onTap: () => Navigator.pop(c, s.key)),
        ]),
      ),
    );
    if (stage == null || stage == opportunity['stage'] || !context.mounted) return;
    String? reason;
    if (stage == 'ClosedLost') {
      reason = await askText(context, 'Lý do thua', required: true);
      if (reason == null || !context.mounted) return;
    }
    if (await run(context, () => api.patch('v1/opportunities/${opportunity['id']}', {'stage': stage, 'lostReason': reason}), 'Đã cập nhật.')) reload();
  }

  @override
  Widget build(BuildContext context) {
    final o = opportunity;
    final color = o['stage'] == 'ClosedWon' ? green : o['stage'] == 'ClosedLost' ? red : brand;
    return RowCard(
      leading: IconBadge(Icons.paid_outlined, color),
      title: o['name'] as String,
      subtitle: [customer, if (o['expectedCloseDate'] != null) 'Dự kiến chốt ${date(o['expectedCloseDate'])}'].whereType<String>().join('\n'),
      footer: Pill('${stages[o['stage']]} · ${o['probability']}%', color),
      trailing: Text(shortMoney(o['amount']), style: const TextStyle(fontWeight: FontWeight.w700, color: ink)),
      onTap: api.can('Opportunities.Edit') ? () => changeStage(context) : null,
    );
  }
}

class CustomerScreen extends StatelessWidget {
  const CustomerScreen(this.customer, {super.key});
  final Map<String, dynamic> customer;

  @override
  Widget build(BuildContext context) {
    final c = customer;
    final id = c['id'] as int;
    final name = c['name'] as String;
    return Scaffold(
      appBar: AppBar(title: Text(name)),
      body: Loader<(List<Map<String, dynamic>>, List<Map<String, dynamic>>, List<Map<String, dynamic>>)>(
        load: () async {
          final contacts = await api.list('v1/contacts', {'customerId': '$id'});
          final opps = api.can('Opportunities.View') ? await api.list('v1/opportunities', {'customerId': '$id'}) : <Map<String, dynamic>>[];
          final acts = api.can('Activities.View') ? await api.list('mobile/v1/activities', {'scope': 'all', 'customerId': '$id'}) : <Map<String, dynamic>>[];
          return (contacts, opps, acts);
        },
        builder: (context, data, reload) => [
          AppCard(
            padding: const EdgeInsets.symmetric(vertical: 14),
            child: Column(children: [
              Initials(name, size: 68),
              const SizedBox(height: 10),
              Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Text(name, textAlign: TextAlign.center, style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w700, color: ink))),
              Text([c['code'], c['kind'] == 'Individual' ? personLine(c) : c['industry']].whereType<String>().where((s) => s.isNotEmpty).join(' · '), style: const TextStyle(color: muted)),
              const SizedBox(height: 8),
              ContactLine(value: c['phone'] as String?, type: 'Customer', id: id, kind: ContactKind.phone),
              ContactLine(value: c['email'] as String?, type: 'Customer', id: id, kind: ContactKind.email),
              ContactLine(value: c['idNumber'] as String?, type: 'Customer', id: id, kind: ContactKind.idCard),
              if (c['address'] != null) ListTile(leading: const Icon(Icons.place_outlined), title: Text([c['address'], c['city']].whereType<String>().join(', '))),
            ]),
          ),
          if (api.can('Activities.Create'))
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 14, 16, 0),
              child: FilledButton.icon(
                icon: const Icon(Icons.add_task),
                label: const Text('Ghi cuộc gọi / cuộc gặp'),
                onPressed: () async {
                  final saved = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => ActivityForm(customerId: id, relatedName: name)));
                  if (saved == true) reload();
                },
              ),
            ),
          const Section('Người liên hệ'),
          if (data.$1.isEmpty) const ListTile(title: Text('Chưa có người liên hệ.')),
          for (final p in data.$1)
            AppCard(
              padding: const EdgeInsets.symmetric(vertical: 8),
              child: Column(children: [
                ListTile(
                  leading: Initials(p['fullName'] as String),
                  title: Text(p['fullName'] as String, style: const TextStyle(fontWeight: FontWeight.w600)),
                  subtitle: p['jobTitle'] == null ? null : Text(p['jobTitle'] as String),
                ),
                ContactLine(value: p['phone'] as String?, type: 'Contact', id: p['id'] as int, kind: ContactKind.phone),
                ContactLine(value: p['email'] as String?, type: 'Contact', id: p['id'] as int, kind: ContactKind.email),
              ]),
            ),
          if (data.$2.isNotEmpty) const Section('Cơ hội'),
          for (final o in data.$2) OpportunityTile(o, reload: reload),
          const Section('Lịch sử chăm sóc'),
          if (data.$3.isEmpty) const ListTile(title: Text('Chưa có hoạt động.')),
          for (final a in data.$3) ActivityTile(a, reload: reload),
        ],
      ),
    );
  }
}

class LeadScreen extends StatefulWidget {
  const LeadScreen(this.lead, {super.key});
  final Map<String, dynamic> lead;

  @override
  State<LeadScreen> createState() => _LeadScreenState();
}

class _LeadScreenState extends State<LeadScreen> {
  late Map<String, dynamic> lead = widget.lead;

  @override
  Widget build(BuildContext context) {
    final id = lead['id'] as int;
    final converted = lead['status'] == 'Converted';
    return Scaffold(
      appBar: AppBar(title: Text(lead['fullName'] as String)),
      body: ListView(children: [
        if (lead['company'] != null) ListTile(leading: const Icon(Icons.business), title: Text(lead['company'] as String), subtitle: lead['jobTitle'] == null ? null : Text(lead['jobTitle'] as String)),
        ContactLine(value: lead['phone'] as String?, type: 'Lead', id: id, kind: ContactKind.phone),
        ContactLine(value: lead['email'] as String?, type: 'Lead', id: id, kind: ContactKind.email),
        ListTile(leading: const Icon(Icons.speed), title: Text('Điểm ${lead['score'] ?? 0} · giá trị dự kiến ${money(lead['estimatedValue'])}')),
        if (lead['description'] != null) ListTile(leading: const Icon(Icons.notes), title: Text(lead['description'] as String)),
        const Section('Trạng thái'),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: Wrap(spacing: 8, children: [
            for (final s in leadStatuses.entries.where((s) => converted ? s.key == 'Converted' : s.key != 'Converted'))
              ChoiceChip(
                label: Text(s.value),
                selected: lead['status'] == s.key,
                onSelected: !api.can('Leads.Edit') || converted
                    ? null
                    : (_) => run(context, () async {
                          final updated = await api.patch('v1/leads/$id', {'status': s.key});
                          if (mounted) setState(() => lead = updated);
                        }),
              ),
          ]),
        ),
        if (api.can('Activities.Create'))
          Padding(
            padding: const EdgeInsets.all(16),
            child: FilledButton.icon(
              icon: const Icon(Icons.add_task),
              label: const Text('Ghi cuộc gọi / cuộc gặp'),
              onPressed: () => Navigator.push(context, MaterialPageRoute(builder: (_) => ActivityForm(leadId: id, relatedName: lead['fullName'] as String))),
            ),
          ),
      ]),
    );
  }
}

class LeadForm extends StatefulWidget {
  const LeadForm({super.key});

  @override
  State<LeadForm> createState() => _LeadFormState();
}

class _LeadFormState extends State<LeadForm> {
  final fields = {
    'fullName': ('Họ tên *', TextInputType.name),
    'company': ('Công ty', TextInputType.text),
    'phone': ('Điện thoại', TextInputType.phone),
    'email': ('Email', TextInputType.emailAddress),
    'description': ('Nhu cầu / ghi chú', TextInputType.multiline),
  };
  late final controllers = {for (final k in fields.keys) k: TextEditingController()};
  bool consent = false;
  bool busy = false;

  Future<void> save() async {
    if (controllers['fullName']!.text.trim().isEmpty) {
      toast(context, 'Nhập họ tên.');
      return;
    }
    setState(() => busy = true);
    final ok = await run(
      context,
      () => api.post('v1/leads', {
        for (final e in controllers.entries)
          if (e.value.text.trim().isNotEmpty) e.key: e.value.text.trim(),
        if (consent) 'consent': true,
      }),
      'Đã thêm lead.',
    );
    if (!mounted) return;
    setState(() => busy = false);
    if (ok) Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Lead mới')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          for (final f in fields.entries)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: TextField(
                controller: controllers[f.key],
                keyboardType: f.value.$2,
                maxLines: f.key == 'description' ? 4 : 1,
                decoration: InputDecoration(labelText: f.value.$1, border: const OutlineInputBorder()),
              ),
            ),
          CheckboxListTile(contentPadding: EdgeInsets.zero, value: consent, onChanged: (v) => setState(() => consent = v ?? false), title: const Text('Khách đồng ý cho xử lý dữ liệu cá nhân')),
          FilledButton(onPressed: busy ? null : save, child: const Text('Lưu')),
        ]),
      );
}
