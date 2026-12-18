begin;
create schema sb_private;
revoke all on schema sb_private from public, anon, authenticated;
create table sb_private.personal (
 person uuid references auth.users on delete cascade,
 slot text check(slot in ('settings','hospital','farmacia','recepcao','loja','faculdade')),
 payload jsonb not null check(octet_length(payload::text)<=3200000),
 saved_at timestamptz not null default now(),
 primary key(person,slot)
);
create table sb_private.admins(person uuid primary key references auth.users on delete cascade);
create table sb_private.companies (
 id uuid primary key default gen_random_uuid(),
 title text not null check(length(title) between 2 and 80),
 enabled boolean not null default true
);
create table sb_private.members (
 company uuid references sb_private.companies on delete cascade,
 person uuid references auth.users on delete cascade,
 manager boolean not null default false,
 available_until timestamptz,
 primary key(company,person)
);
create table sb_private.units (
 id uuid primary key default gen_random_uuid(),
 company uuid not null references sb_private.companies on delete cascade,
 title text not null check(length(title) between 2 and 80),
 topic text not null check(topic in ('hospital','farmacia','recepcao','loja','faculdade')),
 enabled boolean not null default true
);
create table sb_private.tickets (
 id uuid primary key default gen_random_uuid(),
 secret uuid not null unique default gen_random_uuid(),
 room uuid not null unique default gen_random_uuid(),
 unit uuid not null references sb_private.units on delete cascade,
 created timestamptz not null default now(),
 agent uuid references auth.users on delete set null,
 started timestamptz,
 finished timestamptz
);
create index on sb_private.tickets(unit,created);
create index on sb_private.members(person);
alter table sb_private.personal enable row level security;
alter table sb_private.admins enable row level security;
alter table sb_private.companies enable row level security;
alter table sb_private.members enable row level security;
alter table sb_private.units enable row level security;
alter table sb_private.tickets enable row level security;
revoke all on all tables in schema sb_private from public,anon,authenticated;

-- The client cannot select any table. Every read and mutation is scoped by the verified JWT.
create function sb_private.sb_account(op text, arg jsonb default '{}') returns jsonb
language plpgsql security definer set search_path='' as $$
declare
 me uuid:=auth.uid();
 org uuid:=(arg->>'org')::uuid;
 target uuid:=(arg->>'id')::uuid;
 slot_name text:=arg->>'slot';
 is_admin boolean;
 manages boolean;
 result jsonb;
begin
 if me is null or not exists(select 1 from auth.users where id=me and email_confirmed_at is not null) then raise exception 'login required'; end if;
 select exists(select 1 from sb_private.admins where person=me) into is_admin;
 if op='home' then
  return jsonb_build_object('admin',is_admin,
   'slots',coalesce((select jsonb_object_agg(slot,saved_at) from sb_private.personal where person=me),'{}'),
   'companies',coalesce((select jsonb_agg(jsonb_build_object('id',c.id,'title',c.title,'manager',m.manager) order by c.title)
     from sb_private.members m join sb_private.companies c on c.id=m.company where m.person=me and c.enabled),'[]'));
 elsif op='save' then
  if (arg->'consent') is distinct from 'true'::jsonb or jsonb_typeof(arg->'data') is distinct from 'object' then raise exception 'consent required'; end if;
  insert into sb_private.personal values(me,slot_name,arg->'data',now())
   on conflict(person,slot) do update set payload=excluded.payload,saved_at=now();
 elsif op='read' then
  return (select payload from sb_private.personal where person=me and slot=slot_name);
 elsif op='delete' then
  delete from sb_private.personal where person=me and slot=slot_name;
 elsif op='create' then
  if (select count(*) from sb_private.members where person=me and manager)>=10 then raise exception 'company limit';end if;
  insert into sb_private.companies(title) values(btrim(arg->>'title')) returning id into org;
  insert into sb_private.members(company,person,manager) values(org,me,true);
  return to_jsonb(org);
 elsif op='admin' and is_admin then
  return coalesce((select jsonb_agg(to_jsonb(c) order by title) from sb_private.companies c),'[]');
 elsif op='company_status' and is_admin then
  update sb_private.companies set enabled=(arg->>'enabled')::boolean where id=org;
 else
  select m.manager into manages from sb_private.members m join sb_private.companies c on m.company=c.id
    where m.company=org and m.person=me and c.enabled;
  if not found then raise exception 'forbidden'; end if;
  if op='unit' and manages then
   insert into sb_private.units(company,title,topic) values(org,btrim(arg->>'title'),arg->>'topic');
  elsif op='unit_status' and manages then
   update sb_private.units set enabled=(arg->>'enabled')::boolean where company=org and id=target;
  elsif op='add' and manages then
   insert into sb_private.members(company,person) select org,id from auth.users
     where lower(email)=lower(btrim(arg->>'email')) and email_confirmed_at is not null and id<>me
     on conflict do nothing;
   if not found then raise exception 'member unavailable';end if;
  elsif op='remove' and manages then
   update sb_private.tickets t set finished=now() from sb_private.units u where t.unit=u.id and u.company=org
    and t.agent=target and t.finished is null and target<>me;
   delete from sb_private.members where company=org and person=target and not manager;
  elsif op='presence' then
   update sb_private.members set available_until=case when (arg->>'available')::boolean then now()+interval '90 seconds' end
    where person=me and company=org;
  elsif op='claim' then
   update sb_private.tickets t set agent=me,started=now() from sb_private.units u
   where t.unit=u.id and u.company=org and u.enabled and t.id=target and t.started is null and t.finished is null
    and t.created>now()-interval '2 hours' returning to_jsonb(t.room) into result;
   if not found then raise exception 'unavailable';end if;
   return result;
  elsif op='finish' then
   update sb_private.tickets t set finished=now() from sb_private.units u
    where t.unit=u.id and u.company=org and t.id=target and (t.agent=me or manages) and t.finished is null;
  elsif op='board' then
   return jsonb_build_object(
    'units',coalesce((select jsonb_agg(to_jsonb(u) order by title) from sb_private.units u where company=org),'[]'),
    'team',coalesce((select jsonb_agg(jsonb_build_object('id',m.person,'email',case when manages or m.person=me then a.email end,
     'manager',m.manager,'online',coalesce(m.available_until>now(),false))) from sb_private.members m join auth.users a on a.id=m.person where m.company=org),'[]'),
    'tickets',coalesce((select jsonb_agg(jsonb_build_object('id',t.id,'unit',u.title,'topic',u.topic,'created',t.created,
      'started',t.started,'room',case when t.agent=me then t.room end) order by t.created)
     from sb_private.tickets t join sb_private.units u on u.id=t.unit where u.company=org and t.finished is null
      and (t.started is not null or (u.enabled and t.created>now()-interval '2 hours'))),'[]'),
    'report',(select jsonb_build_object('total',count(*),'minutes',coalesce(round(avg(extract(epoch from (t.finished-t.started)))/60,1),0))
     from sb_private.tickets t join sb_private.units u on t.unit=u.id where u.company=org and t.started is not null and t.finished>=now()-interval '30 days'),
    'days',coalesce((select jsonb_agg(to_jsonb(d) order by d.day) from (select t.finished::date as day,count(*) as total
      from sb_private.tickets t join sb_private.units u on t.unit=u.id where u.company=org and t.started is not null and t.finished>=now()-interval '30 days' group by 1) d),'[]'));
  else raise exception 'forbidden'; end if;
 end if;
 return 'true';
end $$;
revoke all on function sb_private.sb_account(text,jsonb) from public,anon;
grant execute on function sb_private.sb_account(text,jsonb) to authenticated;

-- Anonymous visitors can request a ticket or inspect only their own unguessable receipt.
create function sb_private.sb_visit(op text, code uuid) returns jsonb
language plpgsql security definer set search_path='' as $$
declare receipt uuid; data jsonb;
begin
 if op='request' then
  perform 1 from sb_private.units u join sb_private.companies c on c.id=u.company
    where u.id=code and u.enabled and c.enabled for update of u;
  if not found then raise exception 'inactive';end if;
  if (select count(*) from sb_private.tickets where unit=code and created>now()-interval '1 minute')>=20 then raise exception 'busy';end if;
  insert into sb_private.tickets(unit) values(code) returning secret into receipt;
  return to_jsonb(receipt);
 elsif op='unit' then
  select jsonb_build_object('unit',u.title,'company',c.title) into data from sb_private.units u
    join sb_private.companies c on c.id=u.company where u.id=code and u.enabled and c.enabled;
 elsif op='status' then
  select jsonb_build_object('unit',u.title,'company',c.title,'topic',u.topic,
    'room',case when t.started is not null then t.room end) into data
    from sb_private.tickets t join sb_private.units u on u.id=t.unit join sb_private.companies c on c.id=u.company
    where t.secret=code and t.finished is null and c.enabled and (t.started is not null or (u.enabled and t.created>now()-interval '2 hours'));
 elsif op='cancel' then
  update sb_private.tickets set finished=now() where secret=code and finished is null and started is null;
  return to_jsonb(found);
 end if;
 return data;
end $$;
revoke all on function sb_private.sb_visit(text,uuid) from public;
grant execute on function sb_private.sb_visit(text,uuid) to anon,authenticated;
grant usage on schema sb_private to anon,authenticated;
create function public.sb_account(op text,arg jsonb default '{}') returns jsonb
 language sql security invoker set search_path='' as $$ select sb_private.sb_account(op,arg) $$;
create function public.sb_visit(op text,code uuid) returns jsonb
 language sql security invoker set search_path='' as $$ select sb_private.sb_visit(op,code) $$;
revoke all on function public.sb_account(text,jsonb) from public,anon;
grant execute on function public.sb_account(text,jsonb) to authenticated;
revoke all on function public.sb_visit(text,uuid) from public;
grant execute on function public.sb_visit(text,uuid) to anon,authenticated;
commit;
