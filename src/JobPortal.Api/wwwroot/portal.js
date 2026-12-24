/* Job Portal — AngularJS 1.8.2, same-origin API, no persistent credential storage. */
(function () {
'use strict';
var app = angular.module('jobPortal', []);
app.factory('api', ['$http','$q',function($http,$q){
  var session = null, renewal = null, epoch = 0;
  function request(method,path,body,token,params,options){
    if (!/^\/api\/[A-Za-z0-9/-]+$/.test(path)) return $q.reject({status:400,data:{title:'Đường dẫn không hợp lệ.'}});
    var config={method:method,url:path,data:body,params:params,headers:token?{Authorization:'Bearer '+token}:{},cache:false};
    if(options&&options.multipart){config.headers['Content-Type']=undefined;config.transformRequest=angular.identity;}
    if(options&&options.blob)config.responseType='blob';
    return $http(config);
  }
  function adopt(data) {
    if (!data || !data.token || !data.refreshToken || !data.account) throw new Error('Invalid token response');
    session={token:data.token,refreshToken:data.refreshToken,account:data.account};
    return session.account;
  }
  function clear(){epoch++;session=null;renewal=null;}
  function refresh(){
    if(!session)return $q.reject({status:401});
    if(renewal)return renewal;
    var ticket=epoch;
    var promise=request('POST','/api/auth/refresh',{refreshToken:session.refreshToken})
      .then(function(r){if(ticket!==epoch)return $q.reject({status:401});adopt(r.data);return session.token;})
      .catch(function(err){if(ticket===epoch)clear();return $q.reject(err);});
    renewal=promise;
    promise.finally(function(){if(renewal===promise)renewal=null;}).catch(angular.noop);
    return promise;
  }
  function call(method,path,body,params,requiresAuth,options){
    if(requiresAuth && !session)return $q.reject({status:401});
    var token=requiresAuth?session.token:null, ticket=epoch;
    return request(method,path,body,token,params,options).catch(function(err){
      if(err.status!==401 || !requiresAuth || !session || ticket!==epoch)return $q.reject(err);
      var next=session.token!==token?$q.when(session.token):refresh();
      return next.then(function(newToken){
        if(ticket!==epoch)return $q.reject({status:401});
        return request(method,path,body,newToken,params,options);
      }).catch(function(failure){if(failure.status===401&&ticket===epoch)clear();return $q.reject(failure);});
    }).then(function(r){if(requiresAuth && ticket!==epoch)return $q.reject({status:401});return r.data;});
  }
  return {
    account:function(){return session&&session.account;},
    login:function(credentials){
      clear();var ticket=epoch;
      return request('POST','/api/auth/login',credentials).then(function(r){
        if(ticket!==epoch)return $q.reject({status:401});adopt(r.data);
        return call('GET','/api/auth/me',null,null,true);
      }).then(function(me){if(ticket!==epoch)return $q.reject({status:401});session.account=me;return me;})
      .catch(function(err){if(ticket===epoch)clear();return $q.reject(err);});
    },
    register:function(input){return call('POST','/api/auth/register',input,null,false);},
    logout:function(){var token=session&&session.refreshToken;clear();
      return token?request('POST','/api/auth/logout',{refreshToken:token}):$q.when();
    },
    call:call
  };
}]);
app.directive('portalFile',[function(){return{restrict:'A',link:function(scope,element,attrs){element.on('change',function(){var file=element[0].files[0]||null;scope.$applyAsync(function(){scope.$eval(attrs.portalFile,{$file:file});});});}};}]);
app.controller('PortalController',['api','$window',function(api,$window){
  var vm=this;
  vm.levels=['Intern','Fresher','Junior','Middle','Senior','Manager'];
  vm.types=['FullTime','PartTime','Internship','Remote'];
  vm.statuses=['Draft','Pending','Approved','Rejected','Closed','Expired'];
  vm.labels={Intern:'Thực tập sinh',Fresher:'Mới tốt nghiệp',Junior:'Nhân viên',Middle:'Có kinh nghiệm',Senior:'Chuyên gia',Manager:'Quản lý',FullTime:'Toàn thời gian',PartTime:'Bán thời gian',Internship:'Thực tập',Remote:'Từ xa',Draft:'Bản nháp',Pending:'Chờ duyệt',Approved:'Đã duyệt',Rejected:'Từ chối',Closed:'Đã đóng',Expired:'Hết hạn',Admin:'Quản trị viên',Recruiter:'Nhà tuyển dụng',Candidate:'Ứng viên'};
  vm.label=function(c){return vm.labels[c]||c||'—';};
  vm.salary=function(job){
    var n=function(x){return Number(x).toLocaleString('vi-VN');};
    if(job.salaryMin==null && job.salaryMax==null)return 'Thỏa thuận';
    if(job.salaryMin==null)return 'Đến '+n(job.salaryMax)+' ₫';
    if(job.salaryMax==null)return 'Từ '+n(job.salaryMin)+' ₫';
    return n(job.salaryMin)+' – '+n(job.salaryMax)+' ₫';
  };
  vm.view='search';vm.user=null;vm.filter={page:1,pageSize:12,sort:'newest',skillMatch:'any',skillIds:[]};
  vm.jobs={items:[],page:1,totalPages:0,totalItems:0};
  vm.publicCatalogue={categories:[],skills:[]};
  vm.manageFilter={page:1,pageSize:12,sort:'newest',status:'All'};
  vm.manage={items:[],page:1,totalPages:0,totalItems:0};
  vm.credentials={};vm.registration={role:'Candidate'};
  vm.busy=false;vm.error='';vm.notice='';var runId=0;
  function error(err){
    var messages={0:'Không thể kết nối API. Kiểm tra máy chủ.',400:'Dữ liệu chưa hợp lệ.',401:'Phiên làm việc không hợp lệ. Vui lòng đăng nhập lại.',403:'Bạn không có quyền hoặc công ty chưa được duyệt.',404:'Không tìm thấy nội dung.',409:'Trạng thái đã thay đổi hoặc dữ liệu bị trùng.',429:'Quá nhiều yêu cầu. Vui lòng thử lại sau.',500:'Hệ thống gặp lỗi. Vui lòng thử lại.'};
    var detail=err&&err.data, validation=detail&&detail.errors;
    if(validation){var values=[];Object.keys(validation).forEach(function(k){values=values.concat(validation[k]);});return values.join(' ');}
    return (err.status!==500 && detail && detail.title)||messages[err.status]||'Không thể hoàn thành yêu cầu.';
  }
  function perform(action,after){
    if(vm.busy)return;var ticket=++runId;
    vm.busy=true;vm.error='';vm.notice='';
    return action().then(function(data){if(ticket===runId){vm.user=api.account();if(after)after(data);}})
      .catch(function(err){if(ticket!==runId)return;vm.user=api.account();vm.error=error(err);
        if(err.status===401&&!vm.user&&['manage','edit','inspect','catalogue','profile'].indexOf(vm.view)>=0){vm.profile=null;vm.view='login';}
      }).finally(function(){if(ticket===runId)vm.busy=false;});
  }
  function params(source){var output={};Object.keys(source).forEach(function(k){var v=source[k];if(v!==null&&v!==undefined&&v!==''&&(!Array.isArray(v)||v.length))output[k]=v;});return output;}
  vm.nav=function(view){
    if(vm.busy)return;vm.error='';vm.notice='';vm.detail=null;vm.selected=null;vm.profile=null;
    if(view==='profile'){if(!vm.user||vm.user.role!=='Candidate'){vm.view='login';return;}vm.view=view;vm.loadProfile();}
    else if(view==='manage'){if(!vm.user||!['Admin','Recruiter'].includes(vm.user.role)){vm.view='login';return;}vm.view=view;vm.manageFilter={page:1,pageSize:12,sort:'newest',status:vm.user.role==='Admin'?'Pending':'All'};vm.loadManage(1);}
    else if(view==='catalogue'&&vm.user&&vm.user.role==='Admin'){vm.view=view;vm.catalogueKind='skills';vm.catalogueName='';vm.importFileChanged(null);vm.loadCatalogue();}
    else {vm.view=view;if(view==='search')vm.search(1);}
  };
  vm.search=function(page){
    if(page<1||vm.busy)return;
    var q=angular.copy(vm.filter);q.page=page;
    perform(function(){return api.call('GET','/api/jobs',null,params(q),false);},function(data){vm.filter.page=page;vm.jobs=data;});
  };
  vm.toggleSearchSkill=function(skill){
    var ids=vm.filter.skillIds,idx=ids.indexOf(skill.id);if(idx>=0)ids.splice(idx,1);else if(ids.length<20)ids.push(skill.id);
  };
  vm.clearFilters=function(){
    vm.filter={page:1,pageSize:12,sort:'newest',skillMatch:'any',skillIds:[]};vm.search(1);
  };
  vm.publicDetail=function(job){
    vm.view='detail';vm.detail=null;
    perform(function(){return api.call('GET','/api/jobs/'+job.jobId,null,null,!!vm.user);},function(data){vm.detail=data;});
  };
  vm.login=function(){
    var c={email:vm.credentials.email,password:vm.credentials.password};vm.credentials.password='';
    perform(function(){return api.login(c);},function(user){vm.user=user;vm.credentials={};vm.view='search';vm.notice='Chào '+user.fullName+'.';});
  };
  vm.register=function(){
    var c=angular.copy(vm.registration);
    if(c.role!=='Recruiter'){delete c.companyName;delete c.taxCode;}
    vm.registration.password='';
    perform(function(){return api.register(c);},function(){vm.credentials={email:c.email};vm.registration={role:'Candidate'};vm.view='login';vm.notice='Đăng ký thành công. Mời bạn đăng nhập.';});
  };
  vm.logout=function(){
    if(vm.busy)return;
    perform(function(){return api.logout();},function(){vm.user=null;vm.manage={items:[],page:1,totalPages:0,totalItems:0};vm.selected=null;vm.form=null;vm.profile=null;vm.view='search';vm.notice='Đã đăng xuất.';})
      .finally(function(){if(!api.account()){vm.user=null;vm.selected=null;vm.form=null;vm.profile=null;vm.view='search';}});
  };
  function base(){if(!vm.user)return null;return vm.user.role==='Admin'?'/api/admin/jobs':vm.user.role==='Recruiter'?'/api/recruiter/jobs':null;}
  vm.loadManage=function(page){
    if(!base()||page<1)return;var q=angular.copy(vm.manageFilter);q.page=page;
    perform(function(){return api.call('GET',base(),null,params(q),true);},function(data){vm.manageFilter.page=page;vm.manage=data;});
  };
  vm.inspect=function(job){
    if(!base())return;vm.view='inspect';vm.selected=null;vm.reason='';
    perform(function(){return api.call('GET',base()+'/'+job.jobId,null,null,true);},function(data){vm.selected=data;});
  };
  function dateObject(value){if(!value)return null;var a=String(value).slice(0,10).split('-');return new Date(+a[0],+a[1]-1,+a[2]);}
  function dateText(date){if(!(date instanceof Date)||isNaN(date.getTime()))return null;return [date.getFullYear(),String(date.getMonth()+1).padStart(2,'0'),String(date.getDate()).padStart(2,'0')].join('-');}
  vm.canEdit=function(j){return vm.user&&vm.user.role==='Recruiter'&&['Draft','Rejected','Approved'].includes(j.status);};
  vm.openEdit=function(job){
    if(!vm.user||vm.user.role!=='Recruiter'||(job&&!vm.canEdit(job)))return;
    vm.view='edit';vm.form=null;vm.selected=null;
    perform(function(){return api.call('GET','/api/recruiting/catalogue',null,null,true)
      .then(function(catalogue){vm.catalogue=angular.copy(catalogue);return job?api.call('GET','/api/recruiter/jobs/'+job.jobId,null,null,true):null;});},
      function(existing){
        vm.form=existing?angular.copy(existing):{level:'Junior',jobType:'FullTime',quantity:1,skills:[]};
        vm.form.deadline=dateObject(vm.form.deadline);vm.originalStatus=existing&&existing.status;
        if(existing&&!vm.catalogue.categories.some(function(c){return c.id===existing.categoryId;}))
          vm.catalogue.categories.push({id:existing.categoryId,name:'Ngành nghề cũ #'+existing.categoryId+' (ngừng dùng)'});
        vm.skillChoice=null;
      });
  };
  vm.skillAvailable=function(s){return vm.form&&!vm.form.skills.some(function(x){return x.skillId===s.id;});};
  vm.addSkill=function(){
    if(!vm.form||vm.form.skills.length>=20||!vm.skillChoice)return;
    var selected=vm.catalogue.skills.find(function(s){return s.id===vm.skillChoice;});
    if(selected&&vm.skillAvailable(selected))vm.form.skills.push({skillId:selected.id,name:selected.name,isActive:true,isRequired:false});
    vm.skillChoice=null;
  };
  vm.removeSkill=function(index){if(!vm.busy)vm.form.skills.splice(index,1);};
  vm.save=function(){
    if(vm.busy||!vm.form||!vm.user||vm.user.role!=='Recruiter')return;
    var f=vm.form, d=dateText(f.deadline);
    if(!d){vm.error='Chọn hạn nộp hồ sơ.';return;}
    if(f.salaryMin!=null&&f.salaryMax!=null&&f.salaryMin>f.salaryMax){vm.error='Mức lương tối thiểu không thể lớn hơn tối đa.';return;}
    var payload={categoryId:f.categoryId,title:f.title,description:f.description,requirements:f.requirements||null,
      benefits:f.benefits||null,level:f.level,jobType:f.jobType,location:f.location||null,quantity:f.quantity,
      salaryMin:f.salaryMin==null?null:f.salaryMin,salaryMax:f.salaryMax==null?null:f.salaryMax,
      deadline:d,skills:f.skills.map(function(s){return{skillId:s.skillId,isRequired:!!s.isRequired};})};
    if(f.jobId&&vm.originalStatus==='Approved'&&!$window.confirm('Tin đã duyệt sẽ chuyển sang chờ duyệt sau khi lưu. Tiếp tục?'))return;
    perform(function(){return api.call(f.jobId?'PUT':'POST','/api/recruiter/jobs'+(f.jobId?'/'+f.jobId:''),payload,null,true);},function(data){vm.form=null;vm.view='inspect';vm.selected=data;vm.notice='Đã lưu tin tuyển dụng.';});
  };
  vm.actionAllowed=function(j,a){
    if(!j||!vm.user)return false;
    if(vm.user.role==='Admin')return j.status==='Pending'&&(a==='approve'||a==='reject');
    if(vm.user.role==='Recruiter')return ((j.status==='Draft'||j.status==='Rejected')&&a==='submit')||(j.status==='Approved'&&a==='close')||a==='delete';
    return false;
  };
  vm.action=function(j,a){
    if(vm.busy||!vm.actionAllowed(j,a))return;
    var reason=(vm.reason||'').trim();if(a==='reject'&&!reason){vm.error='Nhập lý do từ chối.';return;}
    var confirmations={approve:'Phê duyệt và công khai tin này?',reject:'Từ chối tin này?',submit:'Gửi tin để Admin kiểm duyệt?',close:'Đóng tin này và ngừng nhận ứng tuyển?',delete:'Xóa tin này? API sẽ từ chối nếu đã có đơn ứng tuyển.'};
    if(!$window.confirm(confirmations[a]))return;
    var id=j.jobId, method=a==='delete'?'DELETE':'POST',path=base()+'/'+id+(a==='delete'?'':'/'+a);
    perform(function(){return api.call(method,path,a==='reject'?{reason:reason}:null,null,true);},function(data){
      vm.reason='';vm.notice='Thao tác thành công.';
      if(a==='delete'){vm.selected=null;vm.view='manage';vm.manage.items=vm.manage.items.filter(function(x){return x.jobId!==id;});vm.notice='Đã xóa. Bấm Tìm để cập nhật danh sách.';}
      else{vm.selected=data;vm.view='inspect';}
    });
  };

  vm.profile=null;vm.profileChoices=[];vm.profileSkillChoice=null;vm.profileLevels=['Basic','Good','Expert'];
  vm.profileLevelLabel=function(level){return {Basic:'Cơ bản',Good:'Khá',Expert:'Thành thạo'}[level]||level;};
  vm.loadProfile=function(){
    if(!vm.user||vm.user.role!=='Candidate')return;
    vm.profile=null;vm.profileSkillChoice=null;
    perform(function(){return api.call('GET','/api/jobs/catalogue',null,null,false).then(function(c){
      vm.profileChoices=c.skills;return api.call('GET','/api/candidate/profile',null,null,true);
    });},function(data){vm.profile=angular.copy(data);vm.profile.birthDate=dateObject(data.birthDate);});
  };
  vm.profileSkillAvailable=function(s){return vm.profile&&!vm.profile.skills.some(function(x){return x.skillId===s.id;});};
  vm.addProfileSkill=function(){
    if(!vm.profile||!vm.profileSkillChoice||vm.profile.skills.length>=50)return;
    var s=vm.profileChoices.find(function(x){return x.id===vm.profileSkillChoice;});
    if(s&&vm.profileSkillAvailable(s))vm.profile.skills.push({skillId:s.id,name:s.name,isActive:true,level:'Basic',yearsExperience:null});
    vm.profileSkillChoice=null;
  };
  vm.removeProfileSkill=function(index){if(!vm.busy&&vm.profile)vm.profile.skills.splice(index,1);};
  vm.saveProfile=function(){
    if(!vm.profile||!vm.user||vm.user.role!=='Candidate'||vm.busy)return;
    var f=vm.profile;
    var input={fullName:f.fullName,phone:f.phone||null,birthDate:dateText(f.birthDate),location:f.location||null,
      summary:f.summary||null,desiredPosition:f.desiredPosition||null,desiredSalary:f.desiredSalary==null?null:f.desiredSalary,
      experience:f.experience||null,education:f.education||null,skills:f.skills.map(function(s){
        return {skillId:s.skillId,level:s.level,yearsExperience:s.yearsExperience==null?null:s.yearsExperience};
      })};
    perform(function(){return api.call('PUT','/api/candidate/profile',input,null,true);},function(data){
      vm.profile=angular.copy(data);vm.profile.birthDate=dateObject(data.birthDate);
      if(api.account())api.account().fullName=data.fullName;vm.user=api.account();vm.notice='Đã lưu hồ sơ của bạn.';
    });
  };

  vm.catalogueKind='skills';vm.catalogueRows=[];vm.catalogueName='';vm.importFile=null;vm.importPreview=null;vm.importResult=null;
  function adminCataloguePath(){return vm.user&&vm.user.role==='Admin'?'/api/admin/catalogue/'+vm.catalogueKind:null;}
  function showCatalogue(data){vm.catalogueRows=data.map(function(r){return angular.extend({},r,{editName:r.name});});}
  vm.loadCatalogue=function(){if(!adminCataloguePath())return;
    perform(function(){return api.call('GET',adminCataloguePath(),null,null,true);},showCatalogue);};
  vm.catalogueSave=function(row){
    var path=adminCataloguePath(),name=(row?row.editName:vm.catalogueName||'').trim();if(!path||!name)return;
    perform(function(){return api.call(row?'PUT':'POST',path+(row?'/'+row.id:''),{name:name},null,true).then(function(){return api.call('GET',path,null,null,true);});},
      function(data){showCatalogue(data);vm.catalogueName='';vm.notice='Đã cập nhật danh mục.';});};
  vm.retireCatalogue=function(row){
    var path=adminCataloguePath();if(!path||!row.isActive||!$window.confirm('Ngừng dùng '+row.name+'? Liên kết cũ vẫn được giữ.'))return;
    perform(function(){return api.call('POST',path+'/'+row.id+'/retire',null,null,true).then(function(){return api.call('GET',path,null,null,true);});},showCatalogue);};
  vm.importFileChanged=function(file){vm.importFile=file;vm.importPreview=null;vm.importResult=null;vm.previewFile=null;};
  vm.previewExcel=function(){
    if(!vm.user||vm.user.role!=='Admin'||!vm.importFile)return;
    var file=vm.importFile,form=new FormData();form.append('file',file);vm.importPreview=null;vm.importResult=null;
    perform(function(){return api.call('POST','/api/admin/catalogue/skills/import',form,{preview:true},true,{multipart:true});},
      function(result){if(vm.importFile===file){vm.importPreview=result;vm.previewFile=file;}});};
  vm.commitExcel=function(){
    if(!vm.user||vm.user.role!=='Admin'||!vm.importPreview||vm.importFile!==vm.previewFile)return;
    if(!$window.confirm('Xác nhận nhập từ tệp đã xem trước?'))return;
    var form=new FormData();form.append('file',vm.importFile);
    perform(function(){return api.call('POST','/api/admin/catalogue/skills/import',form,{preview:false},true,{multipart:true});},
      function(result){vm.importResult=result;vm.importPreview=null;vm.previewFile=null;vm.notice='Đã xử lý nhập Excel. Làm mới danh mục để xem danh sách mới.';});};
  vm.downloadTemplate=function(){
    if(!vm.user||vm.user.role!=='Admin')return;
    perform(function(){return api.call('GET','/api/admin/catalogue/skills/template',null,null,true,{blob:true});},function(blob){
      var url=URL.createObjectURL(blob),a=document.createElement('a');a.href=url;a.download='JobPortal-KyNang.xlsx';a.click();setTimeout(function(){URL.revokeObjectURL(url);},1000);});};
  // Public catalogue is optional on older API revisions. Never show protected catalogue to guests.
  api.call('GET','/api/jobs/catalogue',null,null,false).then(function(data){
    if(data&&Array.isArray(data.skills)&&Array.isArray(data.categories))vm.publicCatalogue=data;
  }).catch(angular.noop);
  vm.search(1);
}]);
})();