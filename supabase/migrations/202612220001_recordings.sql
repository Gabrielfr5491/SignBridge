-- Contributed Libras recordings: movement coordinates only. No video, image, sound, name or e-mail.
-- See docs/GRAVACOES.md.
begin;
create table sb_private.phrases (
 id text primary key check(id ~ '^[a-z0-9-]{2,60}$'),
 position int not null unique,
 subject text not null,
 text text not null check(length(text) between 1 and 120),
 -- Name of the avatar sign in models/avatar-signs. Null for a sentence, which people sign in their own way.
 sign text unique check(length(sign) between 1 and 80),
 takes smallint not null default 5 check(takes between 1 and 8),
 enabled boolean not null default true
);
create table sb_private.signers (
 id uuid primary key default gen_random_uuid(),
 secret uuid not null unique default gen_random_uuid(),
 consent_version text not null check(length(consent_version) between 1 and 20),
 use text not null check(use in ('daily','learning')),
 hand text not null check(hand in ('right','left')),
 region text check(region ~ '^[A-Z]{2}$'),
 created timestamptz not null default now()
);
create index on sb_private.signers(created);
create table sb_private.takes (
 id uuid primary key,
 signer uuid not null references sb_private.signers on delete cascade,
 phrase text not null references sb_private.phrases,
 -- Layout 1: 456 bytes per frame. See frontend/src/app/recording/motion.ts.
 layout smallint not null default 1 check(layout=1),
 data bytea not null check(octet_length(data)%456=0 and octet_length(data) between 456*8 and 456*340),
 status text not null default 'pending' check(status in ('pending','approved','rejected')),
 created timestamptz not null default now()
);
create index on sb_private.takes(phrase,signer);
create index on sb_private.takes(signer);
alter table sb_private.phrases enable row level security;
alter table sb_private.signers enable row level security;
alter table sb_private.takes enable row level security;
revoke all on sb_private.phrases,sb_private.signers,sb_private.takes from public,anon,authenticated;

-- A person counts for a phrase after three usable takes.
create view sb_private.phrase_people as
 select phrase,count(*)::int as people from (
  select phrase,signer from sb_private.takes where status<>'rejected' group by 1,2 having count(*)>=3
 ) enough group by phrase;
revoke all on sb_private.phrase_people from public,anon,authenticated;

-- Anonymous contributors only reach their own rows, through an unguessable code.
-- PTnnn error codes become the HTTP status of the response.
create function sb_private.sb_record(op text,code uuid,arg jsonb) returns jsonb
language plpgsql security definer set search_path='' as $$
declare
 me uuid;
 bytes bytea;
 receipt uuid;
 needed int;
begin
 if op='join' then
  if (arg->'consent') is distinct from 'true'::jsonb or (arg->'adult') is distinct from 'true'::jsonb then
   raise sqlstate 'PT400' using message='consent required';
  end if;
  if (select count(*) from sb_private.signers where created>now()-interval '10 minutes')>=60 then
   raise sqlstate 'PT429' using message='busy';
  end if;
  insert into sb_private.signers(consent_version,use,hand,region)
   values(arg->>'version',arg->>'use',arg->>'hand',nullif(arg->>'region','')) returning secret into receipt;
  return to_jsonb(receipt);
 end if;

 -- The lock serialises one person's requests, so the limits below cannot be raced.
 select id into me from sb_private.signers where secret=code for update;
 if not found then raise sqlstate 'PT404' using message='unknown code'; end if;

 if op='next' then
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
    'recorded',(select coalesce(sum(takes),0) from mine),
    'remaining',(select count(*) from open),
    'phrases',coalesce((select jsonb_agg(to_jsonb(o)-'rank' order by o.rank) from open o
     where o.rank<=least(coalesce((arg->>'limit')::int,8),40)),'[]')));
 elsif op='save' then
  if exists(select 1 from sb_private.takes where id=(arg->>'id')::uuid and signer=me) then return 'true'; end if;
  if length(arg->>'data')>210000 then raise sqlstate 'PT413' using message='too long'; end if;
  bytes:=decode(arg->>'data','base64');
  select takes into needed from sb_private.phrases where id=arg->>'phrase' and enabled;
  if not found then
   raise sqlstate 'PT400' using message='unknown phrase';
  end if;
  -- The database is shared with accounts and queues, so recordings never take all of its space.
  if pg_total_relation_size('sb_private.takes')>300*1024*1024 then raise sqlstate 'PT507' using message='full'; end if;
  -- Refused takes can be replaced, but not without an end.
  if (select count(*) filter(where status<>'rejected')>=needed or count(*)>=needed+5
      from sb_private.takes where signer=me and phrase=arg->>'phrase') then
   raise sqlstate 'PT409' using message='enough takes';
  end if;
  insert into sb_private.takes(id,signer,phrase,data) values((arg->>'id')::uuid,me,arg->>'phrase',bytes);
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
create function sb_private.sb_recordings(op text,arg jsonb) returns jsonb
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
     from sb_private.takes where phrase=p.id) t),'[]'));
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
   from sb_private.takes t join sb_private.signers s on s.id=t.signer where t.phrase=arg->>'phrase'),'[]');
 elsif op='take' then
  return (select to_jsonb(translate(encode(data,'base64'),E'\n','')) from sb_private.takes where id=(arg->>'id')::uuid);
 elsif op='review' then
  update sb_private.takes set status=arg->>'status' where id=(arg->>'id')::uuid;
 elsif op='remove' then
  delete from sb_private.signers where id=(arg->>'signer')::uuid;
 elsif op='export' then
  return coalesce((select jsonb_agg(to_jsonb(e) order by e.id) from (
    select t.id,t.signer,t.phrase,p.text,p.sign,s.use,s.hand,s.region,t.layout,translate(encode(t.data,'base64'),E'\n','') as data
    from sb_private.takes t join sb_private.signers s on s.id=t.signer join sb_private.phrases p on p.id=t.phrase
    where t.status='approved' and (arg->>'after' is null or t.id>(arg->>'after')::uuid) order by t.id limit 40) e),'[]');
 else
  raise sqlstate 'PT400' using message='unknown operation';
 end if;
 return 'true';
end $$;
revoke all on function sb_private.sb_record(text,uuid,jsonb) from public;
revoke all on function sb_private.sb_recordings(text,jsonb) from public;
grant execute on function sb_private.sb_record(text,uuid,jsonb) to anon,authenticated;
grant execute on function sb_private.sb_recordings(text,jsonb) to authenticated;

create function public.sb_record(op text,code uuid default null,arg jsonb default '{}') returns jsonb
 language sql security invoker set search_path='' as $$ select sb_private.sb_record(op,code,arg) $$;
create function public.sb_recordings(op text,arg jsonb default '{}') returns jsonb
 language sql security invoker set search_path='' as $$ select sb_private.sb_recordings(op,arg) $$;
revoke all on function public.sb_record(text,uuid,jsonb) from public;
revoke all on function public.sb_recordings(text,jsonb) from public,anon;
grant execute on function public.sb_record(text,uuid,jsonb) to anon,authenticated;
grant execute on function public.sb_recordings(text,jsonb) to authenticated;

-- Short front-desk sentences that share signs with each other and are not in the current model. Every round of eight
-- ends with three of them in a row, because real joints between sentences teach the model to read conversations.
insert into sb_private.phrases(position,id,subject,text,takes) values
 (1,'preciso-de-ajuda','Pedir ajuda','Preciso de ajuda.',5),
 (2,'nao-entendi','Conversar','Não entendi.',5),
 (3,'pode-repetir','Conversar','Pode repetir?',5),
 (4,'pode-escrever','Conversar','Pode escrever?',5),
 (5,'preciso-de-interprete','Pedir ajuda','Preciso de um intérprete de Libras.',5),
 (6,'onde-banheiro','Encontrar um lugar','Onde fica o banheiro?',5),
 (7,'quanto-custa','Comprar','Quanto custa?',5),
 (8,'conversa-ajuda','Conversa','Preciso de ajuda. Não entendi. Pode escrever?',3),
 (9,'obrigado','Cumprimentar','Obrigado.',5),
 (10,'bom-dia','Cumprimentar','Bom dia.',5),
 (11,'oi-tudo-bem','Cumprimentar','Oi, tudo bem?',5),
 (12,'voce-sabe-libras','Conversar','Você sabe Libras?',5),
 (13,'entendi','Conversar','Entendi.',5),
 (14,'mais-devagar','Conversar','Mais devagar, por favor.',5),
 (15,'quero-falar-atendente','Pedir ajuda','Quero falar com o atendente.',5),
 (16,'conversa-atendente','Conversa','Oi, tudo bem? Você sabe Libras? Quero falar com o atendente.',3),
 (17,'onde-pego-senha','Esperar a vez','Onde pego a senha?',5),
 (18,'minha-senha-chamada','Esperar a vez','Minha senha já foi chamada?',5),
 (19,'vim-buscar-documento','Documentos','Vim buscar um documento.',5),
 (20,'esqueci-documento','Documentos','Esqueci meu documento.',5),
 (21,'quero-marcar-horario','Horários','Quero marcar um horário.',5),
 (22,'preciso-mudar-horario','Horários','Preciso mudar o horário.',5),
 (23,'boa-tarde','Cumprimentar','Boa tarde.',5),
 (24,'conversa-documento','Conversa','Boa tarde. Vim buscar um documento. Onde pego a senha?',3),
 (25,'tchau','Cumprimentar','Tchau.',5),
 (26,'por-favor','Cumprimentar','Por favor.',5),
 (27,'sou-surdo','Conversar','Sou surdo(a).',5),
 (28,'vou-esperar','Esperar a vez','Vou esperar.',5),
 (29,'quanto-tempo-esperar','Esperar a vez','Quanto tempo vou esperar?',5),
 (30,'onde-recepcao','Encontrar um lugar','Onde fica a recepção?',5),
 (31,'onde-saida','Encontrar um lugar','Onde fica a saída?',5),
 (32,'conversa-recepcao','Conversa','Sou surdo(a). Onde fica a recepção? Vou esperar.',3),
 (33,'onde-farmacia','Encontrar um lugar','Onde fica a farmácia?',5),
 (34,'que-horas-abre','Horários','Que horas abre?',5),
 (35,'que-horas-fecha','Horários','Que horas fecha?',5),
 (36,'quero-fazer-cadastro','Documentos','Quero fazer meu cadastro.',5),
 (37,'tenho-consulta-hoje','Horários','Tenho consulta hoje.',5),
 (38,'quero-comprar','Comprar','Quero comprar.',5),
 (39,'esta-caro','Comprar','Está caro.',5),
 (40,'conversa-consulta','Conversa','Tenho consulta hoje. Onde fica a farmácia? Que horas fecha?',3),
 (41,'tem-outro-tamanho','Comprar','Tem outro tamanho?',5),
 (42,'tem-outra-cor','Comprar','Tem outra cor?',5),
 (43,'quero-trocar-produto','Comprar','Quero trocar este produto.',5),
 (44,'quero-pagar-dinheiro','Comprar','Quero pagar em dinheiro.',5),
 (45,'preciso-nota-fiscal','Comprar','Preciso da nota fiscal.',5),
 (46,'conversa-troca','Conversa','Tem outro tamanho? Quero trocar este produto. Preciso da nota fiscal.',3);
commit;
