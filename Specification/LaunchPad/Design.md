# About

`LaunchPad` is designed to manage your development environment

For example:

When you powered on your computer, you will need to open a lot of applications, such as `IDE`, `Terminal`, `Browser`, etc.
With this module, you can open all of them with one command.

## Profile

`LaunchPad` supports multiple profiles.

A profile config file looks like this:

```yaml
name: StartUp Profile
define: # array of `Definitions`
  - name: close_window
    value:
      operation:
        - win32:
            - send_messages:
                - close_window:
root: # root project (all the projects will construct a tree)
  - project:
    name: Clash Verge # name
    exec: path/to/clash-verge/executable # path to the executable
    sub_projects: # sub-projects (optional)
      - project:
        name: Visual Studio Code Editors
        exec: code
        base: $HOME/Projects # base path to run the exec
        args: # arguments (joined with space)
          - --new-window
        parallel_options: # parallel options (optional), this will be used to expand the task template
          variables: # variables (optional)
            - project: ["project1", "project2"]
          delay: 3 # each parallel task will wait for 3 seconds after the previous one
        parallel: # parallel task or task template
          - task:
            paralleled_task: true # control whether use `parallel_options` to expand this task template
            parallel_key: project # the key to expand the task template, if you referenced more than one parallel variable, it will expanded as one key to other compositions
            args: # appended argument
              - $_/${project}.code-workspace # $_ is the special variable refer to base path, ${} can refer parallel variables
      - project:
        name: IPFS Desktop
        exec: path/to/ipfs-desktop/executable
        after:
          - operation: # operation is a special task, it will be executed after the project finished
              - win32: # needs to realize `IOperatableNode` interface, which owns a `Operations` property that all realized `IOperationTask` interface
                  - send_messages:
                      - close_window
  - project:
    name: Kleopatra
    exec: path/to/kleopatra/executable
    delay: 3.5 # delay before start the project ()
    requirements: # requirements will be checked after `depends_on` property, but the value of both these properties can be exchanged (any object realized `IRelyableEvent` interface)
      - confirm: # ask user for confirmation before start the project (ConfirmationBox : IConfirmationEvent : IRelyableEvent)
        title: # optional title
        message: # optional message
        icon: # optional icon
    depends_on:
      - project: "Clash Verge" # you can also control dependency tree by depends_on attribute
    after:
      - operation: close_window # you can call operation directly by name
```

This sample workflow will build up a graph of projects, cheese launchpad will use topo sort to sort the projects, and then launch them in order.
