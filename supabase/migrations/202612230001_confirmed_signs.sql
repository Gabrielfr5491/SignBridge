-- The translator can also store the signs that people confirm, only from who turns it on and authorises it.
-- Additive: /gravar works before and after this file. See docs/GRAVACOES.md.
begin;
set local lock_timeout='5s';
-- The text of the translator that the person accepted. Null for who only authorised what they record at /gravar.
alter table sb_private.signers add column translator text check(length(translator) between 1 and 20);
-- A take from the translator has no phrase of the list. It has the sign the person chose and the text they read.
alter table sb_private.takes alter column phrase drop not null,
 add column sign text check(sign ~ '^\S{1,80}$'),
 add column text text check(length(text) between 1 and 120),
 add constraint takes_name check(num_nonnulls(sign,text)=case when phrase is null then 2 else 0 end);
create index on sb_private.takes(sign) where sign is not null;

-- Anonymous contributors only reach their own rows, through an unguessable code.
-- PTnnn error codes become the HTTP status of the response.
create or replace function sb_private.sb_record(op text,code uuid,arg jsonb) returns jsonb
language plpgsql security definer set search_path='' as $$
declare
 me uuid;
 bytes bytea;
 receipt uuid;
 needed int;
 said text:=arg->>'sign';
begin
 if op in ('join','agree') and ((arg->'consent') is distinct from 'true'::jsonb
   or (arg->'adult') is distinct from 'true'::jsonb or arg->>'version' is null) then
  raise sqlstate 'PT400' using message='consent required';
 end if;
 if op='join' then
  if (select count(*) from sb_private.signers where created>now()-interval '10 minutes')>=60 then
   raise sqlstate 'PT429' using message='busy';
  end if;
  insert into sb_private.signers(consent_version,use,hand,region,translator)
   values(arg->>'version',arg->>'use',arg->>'hand',nullif(arg->>'region',''),
    case when (arg->>'translator')::boolean then arg->>'version' end) returning secret into receipt;
  return to_jsonb(receipt);
 end if;

 -- The lock serialises one person's requests, so the limits below cannot be raced.
 select id into me from sb_private.signers where secret=code for update;
 if not found then raise sqlstate 'PT404' using message='unknown code'; end if;

 if op='agree' then
  update sb_private.signers set translator=arg->>'version' where id=me;
 elsif op='next' then
  -- Phrases closest to seven people come first: a complete phrase is worth more than many started ones.
  return (with mine as (
    select phrase,count(*)::int as takes from sb_private.takes where signer=me and status<>'rejected' group by phrase
   ), open as (
    select p.id,p.text,p.subject,p.sign,p.takes,coalesce(m.takes,0) as mine,
     row_number() over(order by coalesce(arg->'skip','[]') ? p.id,m.takes is null,coalesce(c.people,0)>=7,
      case when coalesce(c.people,0)>=7 then c.people else -coalesce(c.people,0) end,p.position) as rank
    from sb_private.phrases p left join mine m on m.phrase=p.id left join sb_private.phrase_people c on c.phrase=p.id
    where p.enabled and coalesce(m.takes,0)<p.takes
   ) select jsonb_build_object(
    'translator',(select translator from sb_private.signers where id=me),
    'recorded',(select coalesce(sum(takes),0) from mine),
    'remaining',(select count(*) from open),
    'phrases',coalesce((select jsonb_agg(to_jsonb(o)-'rank' order by o.rank) from open o
     where o.rank<=least(coalesce((arg->>'limit')::int,8),40)),'[]')));
 elsif op='save' then
  if exists(select 1 from sb_private.takes where id=(arg->>'id')::uuid and signer=me) then return 'true'; end if;
  if length(arg->>'data')>210000 then raise sqlstate 'PT413' using message='too long'; end if;
  bytes:=decode(arg->>'data','base64');
  if said is null then
   select takes into needed from sb_private.phrases where id=arg->>'phrase' and enabled;
   if not found then
    raise sqlstate 'PT400' using message='unknown phrase';
   end if;
  elsif (select translator from sb_private.signers where id=me) is null then
   raise sqlstate 'PT403' using message='not authorised in the translator';
  elsif (select count(*) from sb_private.takes where signer=me and sign is not null)>=500 then
   raise sqlstate 'PT409' using message='enough takes';
  else
   needed:=5;
  end if;
  -- The database is shared with accounts and queues, so recordings never take all of its space.
  if pg_total_relation_size('sb_private.takes')>300*1024*1024 then raise sqlstate 'PT507' using message='full'; end if;
  -- Refused takes can be replaced, but not without an end.
  if (select count(*) filter(where status<>'rejected')>=needed or count(*)>=needed+5
      from sb_private.takes where signer=me and case when said is null then phrase=arg->>'phrase' else sign=said end) then
   raise sqlstate 'PT409' using message='enough takes';
  end if;
  if said is null then
   insert into sb_private.takes(id,signer,phrase,data) values((arg->>'id')::uuid,me,arg->>'phrase',bytes);
  else
   -- What people sign to an attendant is private, and the time would tell which visit it was. The day is enough.
   insert into sb_private.takes(id,signer,sign,text,data,created)
    values((arg->>'id')::uuid,me,said,arg->>'text',bytes,date_trunc('day',now(),'UTC'));
  end if;
 elsif op='undo' then
  delete from sb_private.takes where id=(arg->>'id')::uuid and signer=me;
 elsif op='leave' then
  delete from sb_private.signers where id=me;
 else
  raise sqlstate 'PT400' using message='unknown operation';
 end if;
 return 'true';
end $$;

-- Review and export, only for platform administrators (sb_private.admins).
create or replace function sb_private.sb_recordings(op text,arg jsonb) returns jsonb
language plpgsql security definer set search_path='' as $$
begin
 if auth.uid() is null or not exists(select 1 from sb_private.admins where person=auth.uid()) then
  raise sqlstate 'PT403' using message='forbidden';
 end if;
 if op='summary' then
  return jsonb_build_object(
   'signers',(select count(distinct signer) from sb_private.takes),
   'phrases',coalesce((select jsonb_agg(jsonb_build_object('id',p.id,'text',p.text,'subject',p.subject,'sign',p.sign,
     'people',coalesce(c.people,0),'takes',t.takes,'pending',t.pending,'approved',t.approved) order by p.position)
    from sb_private.phrases p left join sb_private.phrase_people c on c.phrase=p.id
    cross join lateral (select count(*)::int as takes,count(*) filter(where status='pending')::int as pending,
      count(*) filter(where status='approved')::int as approved
     from sb_private.takes where phrase=p.id) t),'[]'),
   'signs',coalesce((select jsonb_agg(to_jsonb(s) order by s.pending desc,s.text,s.sign) from (
    select sign,min(text) as text,count(distinct signer) filter(where status<>'rejected')::int as people,
     count(*)::int as takes,count(*) filter(where status='pending')::int as pending,
     count(*) filter(where status='approved')::int as approved
    from sb_private.takes where sign is not null group by sign) s),'[]'));
 elsif op='open' then
  -- Opens more avatar signs, in the order of frontend/src/app/recording/sign-list.json.
  if jsonb_array_length(arg->'signs')>200 then raise sqlstate 'PT413' using message='too many'; end if;
  insert into sb_private.phrases(id,position,subject,text,sign,takes)
   select 'sinal-'||substr(md5(s.value->>'sign'),1,16),
    (select coalesce(max(position),0) from sb_private.phrases)+s.ordinality,'Sinal',s.value->>'text',s.value->>'sign',3
   from jsonb_array_elements(arg->'signs') with ordinality s
   where not exists(select 1 from sb_private.phrases where sign=s.value->>'sign');
 elsif op='takes' then
  return coalesce((select jsonb_agg(jsonb_build_object('id',t.id,'signer',t.signer,'use',s.use,'hand',s.hand,
    'region',s.region,'status',t.status,'created',t.created) order by s.created,s.id,t.created)
   from sb_private.takes t join sb_private.signers s on s.id=t.signer
   where t.phrase=arg->>'phrase' or t.sign=arg->>'sign'),'[]');
 elsif op='take' then
  return (select to_jsonb(translate(encode(data,'base64'),E'\n','')) from sb_private.takes where id=(arg->>'id')::uuid);
 elsif op='review' then
  update sb_private.takes set status=arg->>'status' where id=(arg->>'id')::uuid;
 elsif op='remove' then
  delete from sb_private.signers where id=(arg->>'signer')::uuid;
 elsif op='export' then
  return coalesce((select jsonb_agg(to_jsonb(e) order by e.id) from (
    select t.id,t.signer,t.phrase,coalesce(p.text,t.text) as text,coalesce(p.sign,t.sign) as sign,s.use,s.hand,s.region,
     t.layout,translate(encode(t.data,'base64'),E'\n','') as data
    from sb_private.takes t join sb_private.signers s on s.id=t.signer left join sb_private.phrases p on p.id=t.phrase
    where t.status='approved' and (arg->>'after' is null or t.id>(arg->>'after')::uuid) order by t.id limit 40) e),'[]');
 else
  raise sqlstate 'PT400' using message='unknown operation';
 end if;
 return 'true';
end $$;
commit;
