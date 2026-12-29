#include "press_queue.h"
#include <cassert>
#include <fstream>
#include <iostream>
#include <string>
using namespace button;

int main(int argc, char **argv) {
    assert(argc==2);
    Defaults d;
    Press p{};
    Switch s;
    assert(!s.sample(true,0,d,p));
    assert(!s.sample(false,5,d,p));
    assert(!s.sample(true,10,d,p));
    unsigned sends = 0;
    for (Time t=11;t<=10010;++t) {
        if (s.sample(true,t,d,p)) {
            assert(t==10+d.max_hold_ms && p.held==d.max_hold_ms && p.seq==1);
            ++sends;
        }
    }
    assert(sends==1 && s.down);
    assert(!s.sample(false,10011,d,p));
    assert(!s.sample(false,10050,d,p));
    assert(!s.sample(true,10100,d,p));
    assert(!s.sample(true,10140,d,p));
    assert(!s.sample(false,10200,d,p));
    assert(s.sample(false,10240,d,p) && p.seq==2 && p.held==100 && p.released==10200);
    assert(percent(3200,d)==0 && percent(0,d)==-1 && percent(2499,d)==-1 && percent(3650,d)==20 && percent(4200,d)==100);
    assert(!sleepDue(d,false,true,true,2000000,0));
    assert(sleepDue(d,false,true,false,2000000,0));
    assert(sleepDue(d,true,true,true,0,0));
    assert(sleepDue(d,false,false,false,0,600000));
    Critical critical;
    for (unsigned i=1;i<d.battery_critical_samples;++i) assert(!critical.sample(3,d));
    assert(!critical.sample(-1,d)); // starts over
    for (unsigned i=1;i<d.battery_critical_samples;++i) assert(!critical.sample(5,d));
    assert(critical.sample(5,d) && !critical.sample(6,d));
    assert(choose(false,true,Pattern::Accepted,true)==Pattern::Held);
    assert(infoLine("btn_a",7,"http://test","wifi",53,"test-abcd") ==
           std::string("ok btn_a ") + FW + " 7 http://test wifi 53 ****abcd");
    assert(infoLine("btn_a",7,"http://test","wifi",53,"wxyz").find("wxyz")==std::string::npos);
    assert(classify(200,false)==Result::Retry);
    Queue small(2);
    assert(small.push({1,0,0}) && small.push({2,0,0}) && !small.push({3,0,0}));
    small.pop();
    assert(small.front(p) && p.seq==2);

    // JSON array of fixed integer triples [time_ms, input (1 press/-1 reboot), status].
    std::ifstream file(argv[1]);
    char c;
    assert(file>>c && c=='[');
    Queue queue(d.press_queue_max);
    Retry retry;
    Time boot=1, seq=0, now;
    int action,status;
    while (file>>c && c!=']') {
        if (c==',') file>>c;
        assert(c=='[');
        file>>now>>c>>action>>c>>status>>c;
        assert(file && c==']');
        auto emit = [&](const char *op,Time id) {
            std::cout<<op<<" "<<boot<<" "<<id<<" "<<now<<"\n";
        };
        if (action<0) {
            ++boot; seq=0; retry={}; queue=Queue(d.press_queue_max);
        } else if (action && !queue.push({++seq,0,now})) emit("drop",seq);
        if (!queue.front(p)) continue;
        if (retry.expired(p,now,d)) emit("drop",p.seq);
        else {
            if (now<retry.due) continue;
            emit("send",p.seq);
            auto result = classify(status,status==200);
            if (result==Result::Retry) { retry.fail(now,d); continue; }
            if (result==Result::Reject) emit("drop",p.seq);
        }
        queue.pop();
        retry={};
    }
    assert(!queue.front(p));
}
